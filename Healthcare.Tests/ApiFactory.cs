using Healthcare.Domain.Entities;
using Healthcare.Infrastructure.Data;
using Healthcare.Tests;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

public class ApiFactory : WebApplicationFactory<Program>
{
    public FakeTimeProvider FakeClock { get; } =
        new FakeTimeProvider(new DateTimeOffset(2025, 12, 22, 7, 0, 0, TimeSpan.FromHours(7)));

    public int DoctorId { get; private set; }

    private const string TestConn =
        "Server=DESKTOP-E89VA8M\\SQLEXPRESS;Database=HealthcareDb_Test;Trusted_Connection=True;TrustServerCertificate=True;MultipleActiveResultSets=True;";

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.ConfigureServices(services =>
        {
            // 1) Replace TimeProvider
            var timeProviderDescriptor = services.SingleOrDefault(s => s.ServiceType == typeof(TimeProvider));
            if (timeProviderDescriptor != null) services.Remove(timeProviderDescriptor);
            services.AddSingleton<TimeProvider>(FakeClock);

            // 2) Replace DbContext to use test DB
            var dbDescriptor = services.SingleOrDefault(s => s.ServiceType == typeof(DbContextOptions<AppDbContext>));
            if (dbDescriptor != null) services.Remove(dbDescriptor);

            services.AddDbContext<AppDbContext>(opt => opt.UseSqlServer(TestConn));

            // 3) Build provider, migrate, seed
            var sp = services.BuildServiceProvider();
            using var scope = sp.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

            db.Database.Migrate();

            // Seed doctor + schedule kalau belum ada
            if (!db.Doctors.Any())
            {
                var doctor = new Doctor
                {
                    TimeZoneId = "Asia/Jakarta",
                    Schedules = new()
                    {
                        new DoctorSchedule
                        {
                            DaysOfWeek = "MO",
                            StartTimeLocal = new TimeSpan(9,0,0),
                            EndTimeLocal   = new TimeSpan(12,0,0)
                        }
                    }
                };

                db.Doctors.Add(doctor);
                db.SaveChanges();
            }

            DoctorId = db.Doctors.Select(d => d.Id).First();
        });
    }

    public async Task ResetAppointmentsAsync()
    {
        using var scope = Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        // EF Core 7/8: ExecuteDeleteAsync
        await db.Appointments.ExecuteDeleteAsync();
        await db.SaveChangesAsync();
    }
}
