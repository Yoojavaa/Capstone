using Microsoft.AspNetCore.Identity.EntityFrameworkCore;

using Microsoft.EntityFrameworkCore;

using capsproject.Models;



namespace capsproject.Data

{

    public class DriveWiseContext : IdentityDbContext<ApplicationUser>

    {

        public DriveWiseContext(DbContextOptions<DriveWiseContext> options) : base(options)

        {

        }



        public DbSet<SensorNode> SensorNodes { get; set; }

        public DbSet<FloodTelemetry> FloodTelemetries { get; set; }

        public DbSet<FloodPolygon> FloodPolygons { get; set; }

        public DbSet<ThresholdSettings> ThresholdSettings { get; set; }

        public DbSet<AlertRecipient> AlertRecipients { get; set; }

        public DbSet<AlertLog> AlertLogs { get; set; }

        public DbSet<AuditLog> AuditLogs { get; set; }



        protected override void OnModelCreating(ModelBuilder modelBuilder)

        {

            base.OnModelCreating(modelBuilder);



            modelBuilder.Entity<SensorNode>()

                .HasKey(s => s.NodeId);

            modelBuilder.Entity<SensorNode>()

                .Property(s => s.BaseElevationMeter)

                .HasColumnType("decimal(5,2)");



            modelBuilder.Entity<FloodTelemetry>()

                .HasKey(t => t.TelemetryId);

            modelBuilder.Entity<FloodTelemetry>()

                .Property(t => t.WaterDepthCM)

                .HasColumnType("decimal(5,2)");



            modelBuilder.Entity<FloodTelemetry>()

                .HasOne(t => t.SensorNode)

                .WithMany(s => s.TelemetryReadings)

                .HasForeignKey(t => t.NodeId)

                .OnDelete(DeleteBehavior.Restrict);



            modelBuilder.Entity<FloodPolygon>()

                .HasKey(p => p.PolygonId);



            modelBuilder.Entity<FloodPolygon>()

                .HasOne(p => p.SensorNode)

                .WithMany(s => s.FloodZones)

                .HasForeignKey(p => p.NodeId)

                .OnDelete(DeleteBehavior.Cascade);



            modelBuilder.Entity<ThresholdSettings>()

                .HasKey(t => t.Id);

            modelBuilder.Entity<ThresholdSettings>()

                .Property(t => t.NormalMaxCm).HasColumnType("decimal(5,2)");

            modelBuilder.Entity<ThresholdSettings>()

                .Property(t => t.WarningMaxCm).HasColumnType("decimal(5,2)");



            modelBuilder.Entity<AlertRecipient>()

                .HasKey(r => r.RecipientId);



            modelBuilder.Entity<AlertLog>()

                .HasKey(a => a.AlertLogId);

            modelBuilder.Entity<AuditLog>()

                .HasKey(a => a.AuditLogId);

        }

    }

}


