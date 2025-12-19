using Healthcare.Domain.Entities;
using Healthcare.Infrastructure.Data;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using System;
using System.Collections.Generic;
using System.Text;
using TimeZoneConverter;

namespace Healthcare.Infrastructure.Services;

public class AppointmentService
{
    private readonly AppDbContext _db;
    private readonly TimeProvider _clock;

    public AppointmentService(AppDbContext db, TimeProvider clock)
    {
        _db = db;
        _clock = clock;
    }

    // rounding ke kelipatan 5 menit (UTC)
    public static DateTimeOffset RoundUpTo5Minutes(DateTimeOffset dt)
    {
        var utc = dt.ToUniversalTime();
        var ticks = TimeSpan.FromMinutes(5).Ticks;
        var roundedTicks = ((utc.Ticks + ticks - 1) / ticks) * ticks;
        return new DateTimeOffset(roundedTicks, TimeSpan.Zero);
    }

    private static string DayCode(DayOfWeek d) => d switch
    {
        DayOfWeek.Monday => "MO",
        DayOfWeek.Tuesday => "TU",
        DayOfWeek.Wednesday => "WE",
        DayOfWeek.Thursday => "TH",
        DayOfWeek.Friday => "FR",
        DayOfWeek.Saturday => "SA",
        DayOfWeek.Sunday => "SU",
        _ => throw new ArgumentOutOfRangeException()
    };

    private static HashSet<string> ParseDays(string daysCsv) =>
        daysCsv.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
               .Select(x => x.ToUpperInvariant())
               .ToHashSet();

    public async Task<List<DateTimeOffset>> GetAvailabilityAsync(
        int doctorId, DateTimeOffset from, DateTimeOffset to, int slotMinutes)
    {
        if (slotMinutes is not (15 or 30 or 60))
            throw new ArgumentException("slot must be 15/30/60");

        var doctor = await _db.Doctors.Include(d => d.Schedules)
            .FirstOrDefaultAsync(d => d.Id == doctorId)
            ?? throw new InvalidOperationException("Doctor not found");

        var tz = TZConvert.GetTimeZoneInfo(doctor.TimeZoneId);

        var fromUtc = from.ToUniversalTime().UtcDateTime;
        var toUtc = to.ToUniversalTime().UtcDateTime;

        if (toUtc <= fromUtc)
            throw new ArgumentException("to must be after from");

        // ambil appointment booked yang overlap range sekali query
        var booked = await _db.Appointments
            .Where(a => a.DoctorId == doctorId && a.Status == AppointmentStatus.Booked)
            .Where(a => a.StartUtc < toUtc && a.EndUtc > fromUtc)
            .ToListAsync();

        var fromLocal = TimeZoneInfo.ConvertTimeFromUtc(fromUtc, tz);
        var toLocal = TimeZoneInfo.ConvertTimeFromUtc(toUtc, tz);

        var results = new List<DateTimeOffset>();

        for (var day = fromLocal.Date; day <= toLocal.Date; day = day.AddDays(1))
        {
            var code = DayCode(day.DayOfWeek);

            foreach (var sched in doctor.Schedules)
            {
                var days = ParseDays(sched.DaysOfWeek);
                if (!days.Contains(code)) continue;

                var workStart = day.Add(sched.StartTimeLocal);
                var workEnd = day.Add(sched.EndTimeLocal);

                // clamp ke range query
                var effectiveStart = workStart < fromLocal ? fromLocal : workStart;
                var effectiveEnd = workEnd > toLocal ? toLocal : workEnd;

                // generate slot start
                var cursor = effectiveStart;

                // align cursor ke kelipatan slotMinutes dari workStart (biar 09:00, 09:30, dst)
                var minutesFromWorkStart = (int)(cursor - workStart).TotalMinutes;
                if (minutesFromWorkStart < 0) minutesFromWorkStart = 0;
                var remainder = minutesFromWorkStart % slotMinutes;
                if (remainder != 0)
                    cursor = cursor.AddMinutes(slotMinutes - remainder);

                while (cursor.AddMinutes(slotMinutes) <= effectiveEnd)
                {
                    var slotStartUtc = TimeZoneInfo.ConvertTimeToUtc(cursor, tz);
                    var slotEndUtc = slotStartUtc.AddMinutes(slotMinutes);

                    var overlaps = booked.Any(a => a.StartUtc < slotEndUtc && a.EndUtc > slotStartUtc);
                    if (!overlaps)
                        results.Add(new DateTimeOffset(slotStartUtc, TimeSpan.Zero));

                    cursor = cursor.AddMinutes(slotMinutes);
                }
            }
        }

        results.Sort();
        return results;
    }

    public async Task<Appointment> BookAsync(int doctorId, int patientId, DateTimeOffset start, int durationMinutes)
    {
        if (durationMinutes is not (15 or 30 or 60))
            throw new ArgumentException("duration must be 15/30/60");

        var doctor = await _db.Doctors.Include(d => d.Schedules)
            .FirstOrDefaultAsync(d => d.Id == doctorId)
            ?? throw new InvalidOperationException("Doctor not found");

        // rounding kelipatan 5 menit
        var roundedStart = RoundUpTo5Minutes(start);
        var startUtc = roundedStart.UtcDateTime;
        var endUtc = startUtc.AddMinutes(durationMinutes);

        // cek jam kerja (timezone-aware)
        var tz = TZConvert.GetTimeZoneInfo(doctor.TimeZoneId);
        var startLocal = TimeZoneInfo.ConvertTimeFromUtc(startUtc, tz);
        var endLocal = TimeZoneInfo.ConvertTimeFromUtc(endUtc, tz);

        var dayCode = DayCode(startLocal.DayOfWeek);
        var sched = doctor.Schedules.FirstOrDefault(s => ParseDays(s.DaysOfWeek).Contains(dayCode));
        if (sched is null)
            throw new InvalidOperationException("Doctor not working on this day");

        if (startLocal.TimeOfDay < sched.StartTimeLocal || endLocal.TimeOfDay > sched.EndTimeLocal)
            throw new ArgumentException("Outside working hours");

        await using var tx = await _db.Database.BeginTransactionAsync();

        // lock per dokter: anti double booking concurrency
        var conn = (SqlConnection)_db.Database.GetDbConnection();
        if (conn.State != System.Data.ConnectionState.Open)
            await conn.OpenAsync();

        await using (var cmd = conn.CreateCommand())
        {
            cmd.Transaction = (SqlTransaction)tx.GetDbTransaction()!;
            cmd.CommandText = "EXEC sp_getapplock @Resource, @LockMode, @LockOwner, @LockTimeout";
            cmd.Parameters.Add(new SqlParameter("@Resource", $"doctor:{doctorId}"));
            cmd.Parameters.Add(new SqlParameter("@LockMode", "Exclusive"));
            cmd.Parameters.Add(new SqlParameter("@LockOwner", "Transaction"));
            cmd.Parameters.Add(new SqlParameter("@LockTimeout", 10000));
            await cmd.ExecuteNonQueryAsync();
        }

        // overlap check
        var overlap = await _db.Appointments
            .Where(a => a.DoctorId == doctorId && a.Status == AppointmentStatus.Booked)
            .AnyAsync(a => a.StartUtc < endUtc && a.EndUtc > startUtc);

        if (overlap)
            throw new BookingConflictException("Overlap with existing appointment");

        var appt = new Appointment
        {
            DoctorId = doctorId,
            PatientId = patientId,
            StartUtc = startUtc,
            EndUtc = endUtc,
            Status = AppointmentStatus.Booked
        };

        _db.Appointments.Add(appt);

        try
        {
            await _db.SaveChangesAsync();
            await tx.CommitAsync();
            return appt;
        }
        catch (DbUpdateException ex)
        {
            // tameng kalau unique index kena
            throw new BookingConflictException("Slot already booked", ex);
        }
    }

    public async Task CancelAsync(int appointmentId, TimeSpan cutoff)
    {
        var nowUtc = _clock.GetUtcNow().UtcDateTime;

        var appt = await _db.Appointments.FindAsync(appointmentId)
                   ?? throw new InvalidOperationException("Appointment not found");

        if (appt.Status == AppointmentStatus.Cancelled)
            return; // idempotent

        if (appt.StartUtc - nowUtc < cutoff)
            throw new BookingConflictException("Cannot cancel, cutoff time passed");

        appt.Status = AppointmentStatus.Cancelled;
        appt.CancelledAtUtc = nowUtc;

        await _db.SaveChangesAsync();
    }
}

public class BookingConflictException : Exception
{
    public BookingConflictException(string message, Exception? inner = null) : base(message, inner) { }
}

