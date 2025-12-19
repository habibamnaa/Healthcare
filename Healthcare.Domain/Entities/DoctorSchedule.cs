using Healthcare.Domain.Entities;
using System;
using System.Collections.Generic;
using System.Text;

public class DoctorSchedule
{
    public int Id { get; set; }
    public int DoctorId { get; set; }
    public Doctor Doctor { get; set; } = null!;

    public string DaysOfWeek { get; set; } = "MO";

    public TimeSpan StartTimeLocal { get; set; } // 09:00
    public TimeSpan EndTimeLocal { get; set; }   // 12:00
}
