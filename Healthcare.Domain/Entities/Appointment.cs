using System;
using System.Collections.Generic;
using System.Text;

namespace Healthcare.Domain.Entities;
public class Appointment
{
    public int Id { get; set; }

    public int DoctorId { get; set; }
    public int PatientId { get; set; }

    public DateTime StartUtc { get; set; }
    public DateTime EndUtc { get; set; }

    public AppointmentStatus Status { get; set; } = AppointmentStatus.Booked;

    public DateTime? CancelledAtUtc { get; set; }

    public byte[] RowVersion { get; set; } = Array.Empty<byte>();
}