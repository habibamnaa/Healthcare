using Healthcare.Domain.Entities;
using Microsoft.EntityFrameworkCore;
namespace Healthcare.Infrastructure.Data;

public class AppDbContext : DbContext
{
    public AppDbContext(DbContextOptions<AppDbContext> options) : base(options) { }

    public DbSet<Doctor> Doctors => Set<Doctor>();
    public DbSet<DoctorSchedule> DoctorSchedules => Set<DoctorSchedule>();
    public DbSet<Appointment> Appointments => Set<Appointment>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Doctor>(b =>
        {
            b.Property(x => x.TimeZoneId).HasMaxLength(64);
        });

        modelBuilder.Entity<DoctorSchedule>(b =>
        {
            b.Property(x => x.DaysOfWeek).HasMaxLength(32);
        });

        modelBuilder.Entity<Appointment>(b =>
        {
            b.Property(x => x.StartUtc).HasColumnType("datetime2");
            b.Property(x => x.EndUtc).HasColumnType("datetime2");

            b.Property(x => x.RowVersion)
             .IsRowVersion();

            b.HasIndex(x => new { x.DoctorId, x.StartUtc });
        });
    }
}
