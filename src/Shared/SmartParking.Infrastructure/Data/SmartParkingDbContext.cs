using System;
using System.IO;

using Microsoft.EntityFrameworkCore;
using Microsoft.Data.Sqlite;

using SmartParking.Domain.DomainModels;

namespace SmartParking.Infrastructure.Data
{
    public class SmartParkingDbContext : DbContext
    {
        /// <summary>Địa chỉ REST của server; mặc định là server chạy trên chính máy này.</summary>
        public static Uri ServerUri
        {
            get
            {
                string? text = Environment.GetEnvironmentVariable("SMARTPARKING_API_BASE");
                if (string.IsNullOrWhiteSpace(text)) text = "http://127.0.0.1:8080";
                return Uri.TryCreate(text.Trim(), UriKind.Absolute, out Uri? uri) && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps)
                    ? uri
                    : throw new InvalidOperationException("SMARTPARKING_API_BASE không hợp lệ: " + text);
            }
        }

        /// <summary>True khi server nằm ở máy khác: database local chỉ là bản sao để hiển thị.</summary>
        public static bool IsRemoteClient => !ServerUri.IsLoopback;

        public static string ResolveLocalDatabasePath()
        {
            if (IsRemoteClient)
                return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "SmartParking", "remote", $"{ServerUri.Host.Replace(':', '_')}_{ServerUri.Port}.sqlite3");
            string? configured = Environment.GetEnvironmentVariable("SP_WPF_DB");
            if (!string.IsNullOrWhiteSpace(configured))
                return Path.GetFullPath(configured);
            // During Visual Studio development use the solution's local data folder.
            for (DirectoryInfo? d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
            {
                if (File.Exists(Path.Combine(d.FullName, "SmartParking.slnx")))
                    return Path.Combine(d.FullName, "data", "shared.sqlite3");
            }
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "SmartParking", "shared.sqlite3");
        }

        public void InitializeLocalDatabase()
        {
            Database.EnsureCreated();
            Database.ExecuteSqlRaw("PRAGMA journal_mode=WAL;");
            Database.ExecuteSqlRaw("PRAGMA busy_timeout=5000;");
        }

        // =====================================================
        // TABLES
        // =====================================================

        public DbSet<ParkingArea> ParkingAreas
        {
            get;
            set;
        } = null!;


        public DbSet<ParkingSlot> ParkingSlots
        {
            get;
            set;
        } = null!;


        public DbSet<Vehicle> Vehicles
        {
            get;
            set;
        } = null!;


        public DbSet<ParkingSession> ParkingSessions
        {
            get;
            set;
        } = null!;


        public DbSet<Payment> Payments
        {
            get;
            set;
        } = null!;


        public DbSet<User> Users
        {
            get;
            set;
        } = null!;


        // =====================================================
        // CONFIGURE DATABASE
        // =====================================================

        protected override void OnConfiguring(
            DbContextOptionsBuilder optionsBuilder)
        {
            if (optionsBuilder.IsConfigured)
            {
                return;
            }


            string dbPath = ResolveLocalDatabasePath();
            Directory.CreateDirectory(Path.GetDirectoryName(dbPath)!);
            optionsBuilder.UseSqlite(new SqliteConnectionStringBuilder
            {
                DataSource = dbPath,
                ForeignKeys = true,
                DefaultTimeout = 5
            }.ToString());
        }


        // =====================================================
        // MODEL CONFIGURATION
        // =====================================================

        protected override void OnModelCreating(
            ModelBuilder modelBuilder)
        {
            base.OnModelCreating(
                modelBuilder
            );


            // =================================================
            // PARKING SESSION
            // =================================================

            modelBuilder.Entity<ParkingSession>()
                .Property(
                    session =>
                        session.ParkingSlot
                )
                .HasColumnName(
                    "ParkingSlotID"
                );


            // =================================================
            // PAYMENT TIME
            // =================================================
            //
            // Hóa đơn Pending chưa được thanh toán,
            // vì vậy PaymentTime phải cho phép NULL.
            //
            // =================================================

            modelBuilder.Entity<Payment>()
                .Property(
                    payment =>
                        payment.PaymentTime
                )
                .HasColumnType(
                    "TEXT"
                )
                .IsRequired(
                    false
                );


            // =================================================
            // ONE SESSION = ONE PAYMENT
            // =================================================
            //
            // Đây là lớp bảo vệ quan trọng nhất.
            //
            // Dù MQTT gửi request 2 lần hoặc code bị double-click,
            // database cũng không được phép tồn tại 2 Payment cùng
            // ParkingSessionID.
            //
            // =================================================

            modelBuilder.Entity<Payment>()
                .HasIndex(
                    payment =>
                        payment.ParkingSessionID
                )
                .IsUnique()
                .HasDatabaseName(
                    "UX_Payments_ParkingSessionID"
                );

            // Mỗi xe và mỗi ô chỉ có một lượt gửi đang mở.
            modelBuilder.Entity<ParkingSession>()
                .HasIndex(x => x.VehicleID)
                .HasFilter("[ExitTime] IS NULL")
                .IsUnique();
            modelBuilder.Entity<ParkingSession>()
                .HasIndex(x => x.ParkingSlot)
                .HasFilter("[ExitTime] IS NULL")
                .IsUnique();
        }
    }
}
