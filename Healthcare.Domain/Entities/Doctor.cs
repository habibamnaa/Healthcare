using System;
using System.Collections.Generic;
using System.Text;
namespace Healthcare.Domain.Entities;
public class Doctor
{
    public int Id { get; set; }

    // Simpan timezone. Bisa "Asia/Jakarta" (IANA) atau Windows ID.
    public string TimeZoneId { get; set; } = "Asia/Jakarta";

    public List<DoctorSchedule> Schedules { get; set; } = new();
}
