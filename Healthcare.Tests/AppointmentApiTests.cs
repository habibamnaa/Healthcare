using Healthcare.Tests;
using System.Net;
using System.Net.Http.Json;
using Xunit;

public class AppointmentApiTests : IClassFixture<ApiFactory>
{
    private readonly ApiFactory _factory;
    private readonly HttpClient _client;

    public AppointmentApiTests(ApiFactory factory)
    {
        _factory = factory;
        _client = factory.CreateClient();
    }

    private string AvailUrl(int doctorId) =>
        $"/doctors/{doctorId}/availability?from=2025-12-22T09:00:00%2B07:00&to=2025-12-22T12:00:00%2B07:00&slot=30";

    // -----------------------
    // TC1: Generate availability dasar
    // -----------------------
    [Fact]
    public async Task TC1_GenerateAvailability_Basic()
    {
        await _factory.ResetAppointmentsAsync();

        var res = await _client.GetAsync(AvailUrl(_factory.DoctorId));
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);

        var slots = await res.Content.ReadFromJsonAsync<List<string>>();
        Assert.NotNull(slots);

        Assert.Equal(new[] { "09:00", "09:30", "10:00", "10:30", "11:00", "11:30" }, slots!);
    }

    // -----------------------
    // TC2: Booking non overlap (09:30)
    // -----------------------
    [Fact]
    public async Task TC2_Booking_NonOverlap()
    {
        await _factory.ResetAppointmentsAsync();

        var create = await _client.PostAsJsonAsync("/appointments", new
        {
            doctorId = _factory.DoctorId,
            patientId = 1001,
            start = "2025-12-22T09:30:00+07:00",
            duration = 30
        });

        Assert.Equal(HttpStatusCode.Created, create.StatusCode);

        // slot 09:30 hilang
        var avail = await _client.GetAsync(AvailUrl(_factory.DoctorId));
        var slots = await avail.Content.ReadFromJsonAsync<List<string>>();
        Assert.DoesNotContain("09:30", slots!);
    }

    // -----------------------
    // TC3: Booking overlap persis (09:45 overlap dengan 09:30–10:00)
    // -----------------------
    [Fact]
    public async Task TC3_Booking_Overlap_Should409()
    {
        await _factory.ResetAppointmentsAsync();

        // buat booking 09:30 dulu
        var first = await _client.PostAsJsonAsync("/appointments", new
        {
            doctorId = _factory.DoctorId,
            patientId = 1001,
            start = "2025-12-22T09:30:00+07:00",
            duration = 30
        });
        Assert.Equal(HttpStatusCode.Created, first.StatusCode);

        // coba overlap 09:45
        var overlap = await _client.PostAsJsonAsync("/appointments", new
        {
            doctorId = _factory.DoctorId,
            patientId = 1002,
            start = "2025-12-22T09:45:00+07:00",
            duration = 30
        });

        Assert.Equal(HttpStatusCode.Conflict, overlap.StatusCode);
    }

    // -----------------------
    // TC4: Booking pada batas akhir (12:00) -> di luar jam kerja
    // -----------------------
    [Fact]
    public async Task TC4_Booking_AtEndBoundary_Should400()
    {
        await _factory.ResetAppointmentsAsync();

        var res = await _client.PostAsJsonAsync("/appointments", new
        {
            doctorId = _factory.DoctorId,
            patientId = 1003,
            start = "2025-12-22T12:00:00+07:00",
            duration = 30
        });

        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
    }

    // Helper: parse id dari response Created
    private static async Task<int> ReadCreatedId(HttpResponseMessage res)
    {
        var dto = await res.Content.ReadFromJsonAsync<CreatedAppointmentResponse>();
        return dto!.Id;
    }

    // -----------------------
    // TC5: Cancel sebelum cut off (now=07:30, start=10:00, cutoff=2 jam) -> OK
    // -----------------------
    [Fact]
    public async Task TC5_Cancel_BeforeCutoff_Should200()
    {
        await _factory.ResetAppointmentsAsync();

        _factory.FakeClock.SetNow(new DateTimeOffset(2025, 12, 22, 7, 30, 0, TimeSpan.FromHours(7)));

        var create = await _client.PostAsJsonAsync("/appointments", new
        {
            doctorId = _factory.DoctorId,
            patientId = 2001,
            start = "2025-12-22T10:00:00+07:00",
            duration = 30
        });
        Assert.Equal(HttpStatusCode.Created, create.StatusCode);

        var id = await ReadCreatedId(create);

        var del = await _client.DeleteAsync($"/appointments/{id}");
        Assert.Equal(HttpStatusCode.OK, del.StatusCode);

        // slot 10:00 balik tersedia
        var avail = await _client.GetAsync(AvailUrl(_factory.DoctorId));
        var slots = await avail.Content.ReadFromJsonAsync<List<string>>();
        Assert.Contains("10:00", slots!);
    }

    // -----------------------
    // TC6: Cancel melewati cut off (now=09:00, start=10:00) -> 409
    // -----------------------
    [Fact]
    public async Task TC6_Cancel_AfterCutoff_Should409()
    {
        await _factory.ResetAppointmentsAsync();

        _factory.FakeClock.SetNow(new DateTimeOffset(2025, 12, 22, 9, 0, 0, TimeSpan.FromHours(7)));

        var create = await _client.PostAsJsonAsync("/appointments", new
        {
            doctorId = _factory.DoctorId,
            patientId = 2002,
            start = "2025-12-22T10:00:00+07:00",
            duration = 30
        });
        Assert.Equal(HttpStatusCode.Created, create.StatusCode);

        var id = await ReadCreatedId(create);

        var del = await _client.DeleteAsync($"/appointments/{id}");
        Assert.Equal(HttpStatusCode.Conflict, del.StatusCode);
    }

    // -----------------------
    // TC7: Concurrency booking (20 concurrent POST slot 10:30) -> 1 sukses, 19 conflict
    // -----------------------
    [Fact]
    public async Task TC7_ConcurrencyBooking_OnlyOneWins()
    {
        await _factory.ResetAppointmentsAsync();

        var payload = new
        {
            doctorId = _factory.DoctorId,
            patientId = 999,
            start = "2025-12-22T10:30:00+07:00",
            duration = 30
        };

        var tasks = Enumerable.Range(0, 20)
            .Select(_ => _client.PostAsJsonAsync("/appointments", payload))
            .ToArray();

        var res = await Task.WhenAll(tasks);

        var created = res.Count(r => r.StatusCode == HttpStatusCode.Created);
        var conflict = res.Count(r => r.StatusCode == HttpStatusCode.Conflict);

        Assert.Equal(1, created);
        Assert.Equal(19, conflict);
    }
}
