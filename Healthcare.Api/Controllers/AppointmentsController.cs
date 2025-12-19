using Healthcare.Infrastructure.Services;
using Microsoft.AspNetCore.Mvc;

namespace Healthcare.Api.Controllers;

[ApiController]
[Route("appointments")]
public class AppointmentsController : ControllerBase
{
    private readonly AppointmentService _svc;
    public AppointmentsController(AppointmentService svc) => _svc = svc;

    public record CreateAppointmentRequest(int DoctorId, int PatientId, DateTimeOffset Start, int Duration);

    [HttpPost]
    public async Task<IActionResult> Create([FromBody] CreateAppointmentRequest req)
    {
        try
        {
            var appt = await _svc.BookAsync(req.DoctorId, req.PatientId, req.Start, req.Duration);
            return Created($"/appointments/{appt.Id}", new
            {
                appt.Id,
                appt.DoctorId,
                appt.PatientId,
                appt.StartUtc,
                appt.EndUtc,
                appt.Status
            });
        }
        catch (BookingConflictException ex)
        {
            return Conflict(new { message = ex.Message });
        }
        catch (ArgumentException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
    }

    [HttpDelete("{id:int}")]
    public async Task<IActionResult> Cancel(int id)
    {
        try
        {
            await _svc.CancelAsync(id, TimeSpan.FromHours(2));
            return Ok(new { message = "Cancelled" });
        }
        catch (BookingConflictException ex)
        {
            return Conflict(new { message = ex.Message });
        }
        catch (InvalidOperationException ex)
        {
            return NotFound(new { message = ex.Message });
        }
    }
}
