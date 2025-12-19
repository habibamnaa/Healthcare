using Healthcare.Infrastructure.Data;
using Healthcare.Infrastructure.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using TimeZoneConverter;

namespace Healthcare.Api.Controllers;

[ApiController]
[Route("doctors")]
public class DoctorsController : ControllerBase
{
    private readonly AppointmentService _svc;
    private readonly AppDbContext _db;

    public DoctorsController(AppointmentService svc, AppDbContext db)
    {
        _svc = svc;
        _db = db;
    }

    [HttpGet("{id:int}/availability")]
    public async Task<IActionResult> Availability(int id, DateTimeOffset from, DateTimeOffset to, int slot)
    {
        var doctor = await _db.Doctors.FirstOrDefaultAsync(d => d.Id == id);
        if (doctor is null)
            return NotFound(new { message = "Doctor not found" });

        var tz = TZConvert.GetTimeZoneInfo(doctor.TimeZoneId);

        // service mengembalikan slot dalam UTC (DateTimeOffset offset 0)
        var slotsUtc = await _svc.GetAvailabilityAsync(id, from, to, slot);

        var slotsLocalTimes = slotsUtc
            .Select(s => TimeZoneInfo.ConvertTime(s, tz))   
            .Select(x => x.ToString("HH:mm"))           
            .Distinct()
            .OrderBy(x => x)
            .ToList();

        return Ok(slotsLocalTimes);
    }
}
