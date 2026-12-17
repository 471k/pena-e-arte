using System;
using Microsoft.EntityFrameworkCore.Migrations;
using MySql.EntityFrameworkCore.Metadata;

#nullable disable

namespace Pena_e_Arte.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class Baseline : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterDatabase()
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "artists",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "char(36)", nullable: false),
                    UserId = table.Column<Guid>(type: "char(36)", nullable: true),
                    FirstName = table.Column<string>(type: "varchar(100)", maxLength: 100, nullable: false),
                    LastName = table.Column<string>(type: "varchar(100)", maxLength: 100, nullable: false),
                    Email = table.Column<string>(type: "varchar(256)", maxLength: 256, nullable: false),
                    Specializations = table.Column<string>(type: "json", nullable: false),
                    HourlyRate = table.Column<decimal>(type: "decimal(18,4)", nullable: true),
                    CommissionRate = table.Column<decimal>(type: "decimal(5,2)", nullable: true),
                    PayArrangement = table.Column<string>(type: "varchar(32)", maxLength: 32, nullable: true),
                    FlatFeePerSession = table.Column<decimal>(type: "decimal(18,4)", nullable: true),
                    Slug = table.Column<string>(type: "varchar(60)", maxLength: 60, nullable: true),
                    Bio = table.Column<string>(type: "varchar(2000)", maxLength: 2000, nullable: true),
                    ProfileImageUrl = table.Column<string>(type: "longtext", nullable: true),
                    IsActive = table.Column<bool>(type: "tinyint(1)", nullable: false, defaultValue: true),
                    AvatarUrl = table.Column<string>(type: "varchar(512)", maxLength: 512, nullable: true),
                    StudioId = table.Column<Guid>(type: "char(36)", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    DeletedAt = table.Column<DateTime>(type: "datetime(6)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_artists", x => x.Id);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "AspNetRoles",
                columns: table => new
                {
                    Id = table.Column<string>(type: "varchar(255)", nullable: false),
                    Name = table.Column<string>(type: "varchar(256)", maxLength: 256, nullable: true),
                    NormalizedName = table.Column<string>(type: "varchar(256)", maxLength: 256, nullable: true),
                    ConcurrencyStamp = table.Column<string>(type: "longtext", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AspNetRoles", x => x.Id);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "AspNetUsers",
                columns: table => new
                {
                    Id = table.Column<string>(type: "varchar(255)", nullable: false),
                    UserName = table.Column<string>(type: "varchar(256)", maxLength: 256, nullable: true),
                    NormalizedUserName = table.Column<string>(type: "varchar(256)", maxLength: 256, nullable: true),
                    Email = table.Column<string>(type: "varchar(256)", maxLength: 256, nullable: true),
                    NormalizedEmail = table.Column<string>(type: "varchar(256)", maxLength: 256, nullable: true),
                    EmailConfirmed = table.Column<bool>(type: "tinyint(1)", nullable: false),
                    PasswordHash = table.Column<string>(type: "longtext", nullable: true),
                    SecurityStamp = table.Column<string>(type: "longtext", nullable: true),
                    ConcurrencyStamp = table.Column<string>(type: "longtext", nullable: true),
                    PhoneNumber = table.Column<string>(type: "longtext", nullable: true),
                    PhoneNumberConfirmed = table.Column<bool>(type: "tinyint(1)", nullable: false),
                    TwoFactorEnabled = table.Column<bool>(type: "tinyint(1)", nullable: false),
                    LockoutEnd = table.Column<DateTimeOffset>(type: "datetime", nullable: true),
                    LockoutEnabled = table.Column<bool>(type: "tinyint(1)", nullable: false),
                    AccessFailedCount = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AspNetUsers", x => x.Id);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "AuditLogEntries",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "char(36)", nullable: false),
                    ActorUserId = table.Column<Guid>(type: "char(36)", nullable: false),
                    ActorRole = table.Column<string>(type: "varchar(20)", maxLength: 20, nullable: false),
                    Action = table.Column<string>(type: "varchar(100)", maxLength: 100, nullable: false),
                    TargetType = table.Column<string>(type: "varchar(50)", maxLength: 50, nullable: false),
                    TargetId = table.Column<Guid>(type: "char(36)", nullable: false),
                    StudioId = table.Column<Guid>(type: "char(36)", nullable: true),
                    Metadata = table.Column<string>(type: "json", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AuditLogEntries", x => x.Id);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "backup_object_expiries",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "char(36)", nullable: false),
                    Bucket = table.Column<string>(type: "varchar(16)", maxLength: 16, nullable: false),
                    KeyHash = table.Column<string>(type: "char(64)", fixedLength: true, maxLength: 64, nullable: false),
                    FirstSeenMissingAt = table.Column<DateTime>(type: "datetime(6)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_backup_object_expiries", x => x.Id);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "BookingDrafts",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "char(36)", nullable: false),
                    UserId = table.Column<Guid>(type: "char(36)", nullable: false),
                    PayloadJson = table.Column<string>(type: "varchar(16000)", maxLength: 16000, nullable: false),
                    ExpiresAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    ClaimedAt = table.Column<DateTime>(type: "datetime(6)", nullable: true),
                    StudioId = table.Column<Guid>(type: "char(36)", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    DeletedAt = table.Column<DateTime>(type: "datetime(6)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_BookingDrafts", x => x.Id);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "campaigns",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "char(36)", nullable: false),
                    Subject = table.Column<string>(type: "varchar(200)", maxLength: 200, nullable: false),
                    BodyHtml = table.Column<string>(type: "mediumtext", nullable: false),
                    Audience = table.Column<string>(type: "varchar(32)", maxLength: 32, nullable: false),
                    Status = table.Column<string>(type: "varchar(16)", maxLength: 16, nullable: false),
                    NoRecentVisitDays = table.Column<int>(type: "int", nullable: true),
                    custom_client_ids = table.Column<string>(type: "json", nullable: false),
                    SentAt = table.Column<DateTime>(type: "datetime(6)", nullable: true),
                    RecipientCount = table.Column<int>(type: "int", nullable: false),
                    DeliveredCount = table.Column<int>(type: "int", nullable: false),
                    FailureReason = table.Column<string>(type: "varchar(500)", maxLength: 500, nullable: true),
                    StudioId = table.Column<Guid>(type: "char(36)", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    DeletedAt = table.Column<DateTime>(type: "datetime(6)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_campaigns", x => x.Id);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "client_notification_preferences",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "char(36)", nullable: false),
                    UserId = table.Column<Guid>(type: "char(36)", nullable: false),
                    StudioId = table.Column<Guid>(type: "char(36)", nullable: false),
                    Type = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: false),
                    Channel = table.Column<string>(type: "varchar(32)", maxLength: 32, nullable: false),
                    IsEnabled = table.Column<bool>(type: "tinyint(1)", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_client_notification_preferences", x => x.Id);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "client_referral_codes",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "char(36)", nullable: false),
                    ReferrerClientId = table.Column<Guid>(type: "char(36)", nullable: false),
                    Code = table.Column<string>(type: "varchar(12)", maxLength: 12, nullable: false),
                    RewardPercent = table.Column<decimal>(type: "decimal(5,2)", precision: 5, scale: 2, nullable: false),
                    RedemptionCount = table.Column<int>(type: "int", nullable: false),
                    StudioId = table.Column<Guid>(type: "char(36)", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    DeletedAt = table.Column<DateTime>(type: "datetime(6)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_client_referral_codes", x => x.Id);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "client_referral_redemptions",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "char(36)", nullable: false),
                    ClientReferralCodeId = table.Column<Guid>(type: "char(36)", nullable: false),
                    RedeemedByClientId = table.Column<Guid>(type: "char(36)", nullable: false),
                    AppointmentId = table.Column<Guid>(type: "char(36)", nullable: false),
                    StudioId = table.Column<Guid>(type: "char(36)", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    DeletedAt = table.Column<DateTime>(type: "datetime(6)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_client_referral_redemptions", x => x.Id);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "client_referral_rewards",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "char(36)", nullable: false),
                    ClientId = table.Column<Guid>(type: "char(36)", nullable: false),
                    SourceRedemptionId = table.Column<Guid>(type: "char(36)", nullable: false),
                    RewardPercent = table.Column<decimal>(type: "decimal(5,2)", precision: 5, scale: 2, nullable: false),
                    IsRedeemed = table.Column<bool>(type: "tinyint(1)", nullable: false),
                    RedeemedOnAppointmentId = table.Column<Guid>(type: "char(36)", nullable: true),
                    StudioId = table.Column<Guid>(type: "char(36)", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    DeletedAt = table.Column<DateTime>(type: "datetime(6)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_client_referral_rewards", x => x.Id);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "ConductReports",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "char(36)", nullable: false),
                    StudioId = table.Column<Guid>(type: "char(36)", nullable: false),
                    ArtistId = table.Column<Guid>(type: "char(36)", nullable: true),
                    AppointmentId = table.Column<Guid>(type: "char(36)", nullable: false),
                    ReporterUserId = table.Column<Guid>(type: "char(36)", nullable: false),
                    ReporterName = table.Column<string>(type: "varchar(200)", maxLength: 200, nullable: false),
                    Category = table.Column<string>(type: "varchar(32)", maxLength: 32, nullable: false),
                    Reason = table.Column<string>(type: "varchar(2000)", maxLength: 2000, nullable: false),
                    AttachmentUrls = table.Column<string>(type: "json", nullable: false),
                    Status = table.Column<string>(type: "varchar(32)", maxLength: 32, nullable: false),
                    ResolutionNote = table.Column<string>(type: "varchar(2000)", maxLength: 2000, nullable: true),
                    ResolvedAt = table.Column<DateTime>(type: "datetime(6)", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ConductReports", x => x.Id);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "ConsentTemplates",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "char(36)", nullable: false),
                    StudioId = table.Column<Guid>(type: "char(36)", nullable: true),
                    Kind = table.Column<string>(type: "varchar(40)", maxLength: 40, nullable: false),
                    Version = table.Column<string>(type: "varchar(50)", maxLength: 50, nullable: false),
                    BodyText = table.Column<string>(type: "longtext", nullable: false),
                    EffectiveFrom = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    IsActive = table.Column<bool>(type: "tinyint(1)", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ConsentTemplates", x => x.Id);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "conversations",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "char(36)", nullable: false),
                    ParticipantAUserId = table.Column<Guid>(type: "char(36)", nullable: false),
                    ParticipantARole = table.Column<string>(type: "varchar(20)", maxLength: 20, nullable: false),
                    ParticipantBUserId = table.Column<Guid>(type: "char(36)", nullable: false),
                    ParticipantBRole = table.Column<string>(type: "varchar(20)", maxLength: 20, nullable: false),
                    LastMessageAt = table.Column<DateTime>(type: "datetime(6)", nullable: true),
                    LastMessagePreview = table.Column<string>(type: "varchar(140)", maxLength: 140, nullable: true),
                    LastMessageSenderUserId = table.Column<Guid>(type: "char(36)", nullable: true),
                    LastMessageAppointmentId = table.Column<Guid>(type: "char(36)", nullable: true),
                    StudioId = table.Column<Guid>(type: "char(36)", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    DeletedAt = table.Column<DateTime>(type: "datetime(6)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_conversations", x => x.Id);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "DataProtectionKeys",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("MySQL:ValueGenerationStrategy", MySQLValueGenerationStrategy.IdentityColumn),
                    FriendlyName = table.Column<string>(type: "longtext", nullable: true),
                    Xml = table.Column<string>(type: "longtext", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DataProtectionKeys", x => x.Id);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "deposit_rules",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "char(36)", nullable: false),
                    Name = table.Column<string>(type: "varchar(100)", maxLength: 100, nullable: false),
                    AmountFixed = table.Column<decimal>(type: "decimal(18,4)", nullable: true),
                    AmountPercent = table.Column<decimal>(type: "decimal(5,2)", nullable: true),
                    IsActive = table.Column<bool>(type: "tinyint(1)", nullable: false),
                    CancellationWindowHours = table.Column<int>(type: "int", nullable: true),
                    RefundPercentOnLateCancel = table.Column<int>(type: "int", nullable: false, defaultValue: 0),
                    StudioId = table.Column<Guid>(type: "char(36)", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    DeletedAt = table.Column<DateTime>(type: "datetime(6)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_deposit_rules", x => x.Id);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "exchange_rates",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "char(36)", nullable: false),
                    BaseCurrency = table.Column<string>(type: "varchar(3)", maxLength: 3, nullable: false),
                    QuoteCurrency = table.Column<string>(type: "varchar(3)", maxLength: 3, nullable: false),
                    RateDate = table.Column<DateOnly>(type: "date", nullable: false),
                    Rate = table.Column<decimal>(type: "decimal(18,6)", precision: 18, scale: 6, nullable: false),
                    Source = table.Column<string>(type: "varchar(20)", maxLength: 20, nullable: false),
                    PublishedAtUtc = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    FetchedAtUtc = table.Column<DateTime>(type: "datetime(6)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_exchange_rates", x => x.Id);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "FeedbackReports",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "char(36)", nullable: false),
                    StudioId = table.Column<Guid>(type: "char(36)", nullable: false),
                    SubmitterUserId = table.Column<Guid>(type: "char(36)", nullable: false),
                    SubmitterRole = table.Column<string>(type: "varchar(20)", maxLength: 20, nullable: false),
                    StudioName = table.Column<string>(type: "varchar(200)", maxLength: 200, nullable: false),
                    Type = table.Column<string>(type: "varchar(30)", maxLength: 30, nullable: false),
                    Title = table.Column<string>(type: "varchar(150)", maxLength: 150, nullable: false),
                    Body = table.Column<string>(type: "varchar(2000)", maxLength: 2000, nullable: false),
                    Status = table.Column<string>(type: "varchar(20)", maxLength: 20, nullable: false),
                    AdminNote = table.Column<string>(type: "varchar(1000)", maxLength: 1000, nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    ResolvedAt = table.Column<DateTime>(type: "datetime(6)", nullable: true),
                    AttachmentUrls = table.Column<string>(type: "json", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_FeedbackReports", x => x.Id);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "gift_cards",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "char(36)", nullable: false),
                    Code = table.Column<string>(type: "varchar(20)", maxLength: 20, nullable: false),
                    InitialBalance = table.Column<decimal>(type: "decimal(18,4)", nullable: false),
                    RemainingBalance = table.Column<decimal>(type: "decimal(18,4)", nullable: false),
                    Currency = table.Column<string>(type: "varchar(3)", maxLength: 3, nullable: false),
                    PurchaserEmail = table.Column<string>(type: "varchar(320)", maxLength: 320, nullable: false),
                    RecipientEmail = table.Column<string>(type: "varchar(320)", maxLength: 320, nullable: true),
                    Status = table.Column<string>(type: "varchar(20)", maxLength: 20, nullable: false),
                    ProviderReferenceId = table.Column<string>(type: "varchar(255)", maxLength: 255, nullable: true),
                    ClientToken = table.Column<string>(type: "varchar(500)", maxLength: 500, nullable: true),
                    Provider = table.Column<string>(type: "varchar(32)", maxLength: 32, nullable: false),
                    ReferenceCurrency = table.Column<string>(type: "varchar(3)", maxLength: 3, nullable: true),
                    ReferenceRate = table.Column<decimal>(type: "decimal(18,6)", nullable: true),
                    ReferenceRateDate = table.Column<DateOnly>(type: "date", nullable: true),
                    ReferenceRateSource = table.Column<string>(type: "varchar(20)", maxLength: 20, nullable: true),
                    ReferenceAmount = table.Column<decimal>(type: "decimal(18,4)", nullable: true),
                    StudioId = table.Column<Guid>(type: "char(36)", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    DeletedAt = table.Column<DateTime>(type: "datetime(6)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_gift_cards", x => x.Id);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "help_search_logs",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "char(36)", nullable: false),
                    UserId = table.Column<Guid>(type: "char(36)", nullable: false),
                    Role = table.Column<string>(type: "varchar(20)", maxLength: 20, nullable: false),
                    Query = table.Column<string>(type: "varchar(200)", maxLength: 200, nullable: false),
                    ResultCount = table.Column<int>(type: "int", nullable: false),
                    StudioId = table.Column<Guid>(type: "char(36)", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    DeletedAt = table.Column<DateTime>(type: "datetime(6)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_help_search_logs", x => x.Id);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "ImpersonationSessions",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "char(36)", nullable: false),
                    ActorUserId = table.Column<Guid>(type: "char(36)", nullable: false),
                    ReasonCode = table.Column<string>(type: "varchar(500)", maxLength: 500, nullable: false),
                    ExpiresAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    EndedAt = table.Column<DateTime>(type: "datetime(6)", nullable: true),
                    StudioId = table.Column<Guid>(type: "char(36)", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    DeletedAt = table.Column<DateTime>(type: "datetime(6)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ImpersonationSessions", x => x.Id);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "intake_form_templates",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "char(36)", nullable: false),
                    IsActive = table.Column<bool>(type: "tinyint(1)", nullable: false),
                    FieldSchemaJson = table.Column<string>(type: "text", nullable: false),
                    StudioId = table.Column<Guid>(type: "char(36)", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    DeletedAt = table.Column<DateTime>(type: "datetime(6)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_intake_form_templates", x => x.Id);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "notification_logs",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "char(36)", nullable: false),
                    RecipientId = table.Column<Guid>(type: "char(36)", nullable: true),
                    RecipientType = table.Column<string>(type: "varchar(32)", maxLength: 32, nullable: false),
                    Channel = table.Column<string>(type: "varchar(32)", maxLength: 32, nullable: false),
                    Subject = table.Column<string>(type: "varchar(500)", maxLength: 500, nullable: true),
                    Body = table.Column<string>(type: "text", nullable: false),
                    SentAt = table.Column<DateTime>(type: "datetime(6)", nullable: true),
                    IsSuccess = table.Column<bool>(type: "tinyint(1)", nullable: false),
                    AppointmentId = table.Column<Guid>(type: "char(36)", nullable: true),
                    Kind = table.Column<string>(type: "varchar(32)", maxLength: 32, nullable: true),
                    StudioId = table.Column<Guid>(type: "char(36)", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    DeletedAt = table.Column<DateTime>(type: "datetime(6)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_notification_logs", x => x.Id);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "NotificationSeenMarkers",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "char(36)", nullable: false),
                    UserId = table.Column<Guid>(type: "char(36)", nullable: false),
                    StudioId = table.Column<Guid>(type: "char(36)", nullable: false),
                    SeenAt = table.Column<DateTime>(type: "datetime(6)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_NotificationSeenMarkers", x => x.Id);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "owner_monthly_reports",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "char(36)", nullable: false),
                    Month = table.Column<DateOnly>(type: "date", nullable: false),
                    DepositsKeptCount = table.Column<int>(type: "int", nullable: false),
                    DepositsKeptAmount = table.Column<decimal>(type: "decimal(12,2)", precision: 12, scale: 2, nullable: false),
                    Currency = table.Column<string>(type: "varchar(3)", maxLength: 3, nullable: false),
                    DepositsOtherCurrencyCount = table.Column<int>(type: "int", nullable: false),
                    AfterHoursBookingsCount = table.Column<int>(type: "int", nullable: false),
                    RemindersSentSms = table.Column<int>(type: "int", nullable: false),
                    RemindersSentEmail = table.Column<int>(type: "int", nullable: false),
                    GeneratedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    EmailedAt = table.Column<DateTime>(type: "datetime(6)", nullable: true),
                    StudioId = table.Column<Guid>(type: "char(36)", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    DeletedAt = table.Column<DateTime>(type: "datetime(6)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_owner_monthly_reports", x => x.Id);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "packages",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "char(36)", nullable: false),
                    Name = table.Column<string>(type: "varchar(150)", maxLength: 150, nullable: false),
                    SessionCount = table.Column<int>(type: "int", nullable: false),
                    Price = table.Column<decimal>(type: "decimal(18,4)", nullable: false),
                    IsActive = table.Column<bool>(type: "tinyint(1)", nullable: false),
                    StudioId = table.Column<Guid>(type: "char(36)", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    DeletedAt = table.Column<DateTime>(type: "datetime(6)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_packages", x => x.Id);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "plans",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "char(36)", nullable: false),
                    Name = table.Column<string>(type: "varchar(100)", maxLength: 100, nullable: false),
                    YearlyDiscountPercent = table.Column<int>(type: "int", nullable: false),
                    AllowBrandingRemoval = table.Column<bool>(type: "tinyint(1)", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    MaxArtists = table.Column<int>(type: "int", nullable: true),
                    MaxAppointmentsPerMonth = table.Column<int>(type: "int", nullable: true),
                    MaxNotificationsPerMonth = table.Column<int>(type: "int", nullable: true),
                    MaxStorageGb = table.Column<int>(type: "int", nullable: true),
                    MaxLocations = table.Column<int>(type: "int", nullable: true),
                    MaxSmsPerMonth = table.Column<int>(type: "int", nullable: true),
                    AllowApiAccess = table.Column<bool>(type: "tinyint(1)", nullable: false, defaultValue: false),
                    PrioritySupport = table.Column<bool>(type: "tinyint(1)", nullable: false, defaultValue: false),
                    AllowMarketingCampaigns = table.Column<bool>(type: "tinyint(1)", nullable: false, defaultValue: false),
                    MaxCampaignEmailsPerMonth = table.Column<int>(type: "int", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_plans", x => x.Id);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "pok_subscription_events",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "char(36)", nullable: false),
                    EventId = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: false),
                    EventType = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: false),
                    PokSubscriptionId = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: false),
                    PokPlanId = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: false),
                    SubscriptionStatus = table.Column<string>(type: "varchar(32)", maxLength: 32, nullable: true),
                    EventCreatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    ReceivedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    RawBody = table.Column<string>(type: "longtext", nullable: false),
                    ProcessedAt = table.Column<DateTime>(type: "datetime(6)", nullable: true),
                    ProcessingAttempts = table.Column<int>(type: "int", nullable: false),
                    LastError = table.Column<string>(type: "varchar(255)", maxLength: 255, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_pok_subscription_events", x => x.Id);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "promo_codes",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "char(36)", nullable: false),
                    Code = table.Column<string>(type: "varchar(40)", maxLength: 40, nullable: false),
                    AmountFixed = table.Column<decimal>(type: "decimal(18,4)", nullable: true),
                    AmountPercent = table.Column<decimal>(type: "decimal(5,2)", nullable: true),
                    ExpiresAt = table.Column<DateTime>(type: "datetime(6)", nullable: true),
                    MaxRedemptions = table.Column<int>(type: "int", nullable: true),
                    RedemptionCount = table.Column<int>(type: "int", nullable: false, defaultValue: 0),
                    IsActive = table.Column<bool>(type: "tinyint(1)", nullable: false),
                    StudioId = table.Column<Guid>(type: "char(36)", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    DeletedAt = table.Column<DateTime>(type: "datetime(6)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_promo_codes", x => x.Id);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "services",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "char(36)", nullable: false),
                    Name = table.Column<string>(type: "varchar(100)", maxLength: 100, nullable: false),
                    Description = table.Column<string>(type: "varchar(2000)", maxLength: 2000, nullable: true),
                    DurationMinutes = table.Column<int>(type: "int", nullable: false),
                    Price = table.Column<decimal>(type: "decimal(18,4)", nullable: true),
                    DepositAmount = table.Column<decimal>(type: "decimal(18,4)", nullable: true),
                    IsActive = table.Column<bool>(type: "tinyint(1)", nullable: false),
                    RequiresConsentForm = table.Column<bool>(type: "tinyint(1)", nullable: false),
                    RequiresIntakeForm = table.Column<bool>(type: "tinyint(1)", nullable: false),
                    RequiresReferenceImage = table.Column<bool>(type: "tinyint(1)", nullable: false),
                    RequiresDepositPaid = table.Column<bool>(type: "tinyint(1)", nullable: false),
                    StudioId = table.Column<Guid>(type: "char(36)", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    DeletedAt = table.Column<DateTime>(type: "datetime(6)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_services", x => x.Id);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "social_account_links",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "char(36)", nullable: false),
                    SubjectType = table.Column<string>(type: "varchar(16)", maxLength: 16, nullable: false),
                    SubjectId = table.Column<Guid>(type: "char(36)", nullable: false),
                    Platform = table.Column<string>(type: "varchar(16)", maxLength: 16, nullable: false),
                    Handle = table.Column<string>(type: "varchar(60)", maxLength: 60, nullable: false),
                    IsVerified = table.Column<bool>(type: "tinyint(1)", nullable: false),
                    VerifiedAt = table.Column<DateTime>(type: "datetime(6)", nullable: true),
                    VerificationMethod = table.Column<string>(type: "varchar(16)", maxLength: 16, nullable: true),
                    ExternalUserId = table.Column<string>(type: "longtext", nullable: true),
                    AlternateExternalUserId = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: true),
                    EncryptedToken = table.Column<string>(type: "TEXT", nullable: true),
                    TokenExpiresAt = table.Column<DateTime>(type: "datetime(6)", nullable: true),
                    PendingVerificationCode = table.Column<string>(type: "varchar(32)", maxLength: 32, nullable: true),
                    PendingCodeExpiresAt = table.Column<DateTime>(type: "datetime(6)", nullable: true),
                    StudioId = table.Column<Guid>(type: "char(36)", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    DeletedAt = table.Column<DateTime>(type: "datetime(6)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_social_account_links", x => x.Id);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "studio_api_keys",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "char(36)", nullable: false),
                    KeyHash = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: false),
                    KeyPrefix = table.Column<string>(type: "varchar(16)", maxLength: 16, nullable: false),
                    LastUsedAt = table.Column<DateTime>(type: "datetime(6)", nullable: true),
                    RevokedAt = table.Column<DateTime>(type: "datetime(6)", nullable: true),
                    StudioId = table.Column<Guid>(type: "char(36)", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    DeletedAt = table.Column<DateTime>(type: "datetime(6)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_studio_api_keys", x => x.Id);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "studio_notification_preferences",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "char(36)", nullable: false),
                    Type = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: false),
                    Channel = table.Column<string>(type: "varchar(32)", maxLength: 32, nullable: false),
                    IsEnabled = table.Column<bool>(type: "tinyint(1)", nullable: false),
                    StudioId = table.Column<Guid>(type: "char(36)", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    DeletedAt = table.Column<DateTime>(type: "datetime(6)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_studio_notification_preferences", x => x.Id);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "StudioClosures",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "char(36)", nullable: false),
                    StartDate = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    EndDate = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    Reason = table.Column<string>(type: "varchar(500)", maxLength: 500, nullable: false),
                    StudioId = table.Column<Guid>(type: "char(36)", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    DeletedAt = table.Column<DateTime>(type: "datetime(6)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_StudioClosures", x => x.Id);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "StudioCredentialRefs",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "char(36)", nullable: false),
                    Provider = table.Column<string>(type: "varchar(20)", maxLength: 20, nullable: false),
                    SecretPath = table.Column<string>(type: "varchar(400)", maxLength: 400, nullable: false),
                    StudioId = table.Column<Guid>(type: "char(36)", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    DeletedAt = table.Column<DateTime>(type: "datetime(6)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_StudioCredentialRefs", x => x.Id);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "StudioHours",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "char(36)", nullable: false),
                    DayOfWeek = table.Column<int>(type: "int", nullable: false),
                    StartTime = table.Column<TimeSpan>(type: "time(6)", nullable: false),
                    EndTime = table.Column<TimeSpan>(type: "time(6)", nullable: false),
                    IsOpen = table.Column<bool>(type: "tinyint(1)", nullable: false),
                    StudioId = table.Column<Guid>(type: "char(36)", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    DeletedAt = table.Column<DateTime>(type: "datetime(6)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_StudioHours", x => x.Id);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "studios",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "char(36)", nullable: false),
                    Name = table.Column<string>(type: "varchar(200)", maxLength: 200, nullable: false),
                    Slug = table.Column<string>(type: "varchar(100)", maxLength: 100, nullable: false),
                    City = table.Column<string>(type: "varchar(100)", maxLength: 100, nullable: false),
                    OwnerEmail = table.Column<string>(type: "varchar(256)", maxLength: 256, nullable: false),
                    Description = table.Column<string>(type: "varchar(1000)", maxLength: 1000, nullable: true),
                    CoverImageUrl = table.Column<string>(type: "varchar(500)", maxLength: 500, nullable: true),
                    PhoneNumber = table.Column<string>(type: "longtext", nullable: true),
                    InstagramHandle = table.Column<string>(type: "longtext", nullable: true),
                    Nipt = table.Column<string>(type: "varchar(10)", maxLength: 10, nullable: true),
                    AddressLine1 = table.Column<string>(type: "varchar(300)", maxLength: 300, nullable: true),
                    AddressLine2 = table.Column<string>(type: "varchar(150)", maxLength: 150, nullable: true),
                    PostalCode = table.Column<string>(type: "varchar(20)", maxLength: 20, nullable: true),
                    Latitude = table.Column<double>(type: "double", nullable: false),
                    Longitude = table.Column<double>(type: "double", nullable: false),
                    Timezone = table.Column<string>(type: "varchar(100)", maxLength: 100, nullable: false, defaultValue: "Europe/Tirane"),
                    CountryCode = table.Column<string>(type: "char(2)", fixedLength: true, maxLength: 2, nullable: false),
                    Currency = table.Column<string>(type: "char(3)", fixedLength: true, maxLength: 3, nullable: false),
                    IsActive = table.Column<bool>(type: "tinyint(1)", nullable: false),
                    IsSolo = table.Column<bool>(type: "tinyint(1)", nullable: false, defaultValue: false),
                    IsPublished = table.Column<bool>(type: "tinyint(1)", nullable: false, defaultValue: true),
                    ListedOnDiscover = table.Column<bool>(type: "tinyint(1)", nullable: false, defaultValue: true),
                    ShowPlatformBranding = table.Column<bool>(type: "tinyint(1)", nullable: false),
                    SlugLockedAt = table.Column<DateTime>(type: "datetime(6)", nullable: true),
                    ClosedAt = table.Column<DateTime>(type: "datetime(6)", nullable: true),
                    HoursReviewedAt = table.Column<DateTime>(type: "datetime(6)", nullable: true),
                    BookingSlotStepMinutes = table.Column<int>(type: "int", nullable: true),
                    DefaultPayArrangement = table.Column<string>(type: "varchar(32)", maxLength: 32, nullable: false, defaultValue: "Commission"),
                    DefaultCommissionRate = table.Column<decimal>(type: "decimal(5,2)", nullable: true),
                    DefaultFlatFeePerSession = table.Column<decimal>(type: "decimal(18,4)", nullable: true),
                    PayModelReviewedAt = table.Column<DateTime>(type: "datetime(6)", nullable: true),
                    TrialExpiresAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    StorageUsageBytes = table.Column<long>(type: "bigint", nullable: false, defaultValue: 0L),
                    PendingReferralCodeId = table.Column<Guid>(type: "char(36)", nullable: true),
                    PokMerchantId = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_studios", x => x.Id);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "traffic_daily_aggregates",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "char(36)", nullable: false),
                    Date = table.Column<DateOnly>(type: "date", nullable: false),
                    StudioId = table.Column<Guid>(type: "char(36)", nullable: true),
                    Role = table.Column<string>(type: "varchar(20)", maxLength: 20, nullable: true),
                    CountryCode = table.Column<string>(type: "varchar(2)", maxLength: 2, nullable: true),
                    VisitCount = table.Column<int>(type: "int", nullable: false),
                    UniqueVisitorCount = table.Column<int>(type: "int", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_traffic_daily_aggregates", x => x.Id);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "traffic_events",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "char(36)", nullable: false),
                    VisitorId = table.Column<Guid>(type: "char(36)", nullable: false),
                    UserId = table.Column<Guid>(type: "char(36)", nullable: true),
                    Role = table.Column<string>(type: "varchar(20)", maxLength: 20, nullable: true),
                    StudioId = table.Column<Guid>(type: "char(36)", nullable: true),
                    Path = table.Column<string>(type: "varchar(200)", maxLength: 200, nullable: false),
                    CountryCode = table.Column<string>(type: "varchar(2)", maxLength: 2, nullable: true),
                    Country = table.Column<string>(type: "varchar(100)", maxLength: 100, nullable: true),
                    RegionCode = table.Column<string>(type: "varchar(10)", maxLength: 10, nullable: true),
                    Region = table.Column<string>(type: "varchar(100)", maxLength: 100, nullable: true),
                    City = table.Column<string>(type: "varchar(100)", maxLength: 100, nullable: true),
                    PostalCode = table.Column<string>(type: "varchar(20)", maxLength: 20, nullable: true),
                    ContinentCode = table.Column<string>(type: "varchar(2)", maxLength: 2, nullable: true),
                    Continent = table.Column<string>(type: "varchar(100)", maxLength: 100, nullable: true),
                    Latitude = table.Column<double>(type: "double", nullable: true),
                    Longitude = table.Column<double>(type: "double", nullable: true),
                    AccuracyRadiusKm = table.Column<int>(type: "int", nullable: true),
                    TimeZone = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: true),
                    AsnNumber = table.Column<long>(type: "bigint", nullable: true),
                    AsnOrganization = table.Column<string>(type: "varchar(256)", maxLength: 256, nullable: true),
                    IpHash = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: true),
                    DeviceType = table.Column<string>(type: "varchar(20)", maxLength: 20, nullable: true),
                    Browser = table.Column<string>(type: "varchar(50)", maxLength: 50, nullable: true),
                    Os = table.Column<string>(type: "varchar(50)", maxLength: 50, nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_traffic_events", x => x.Id);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "user_sessions",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "char(36)", nullable: false),
                    UserId = table.Column<Guid>(type: "char(36)", nullable: false),
                    TokenHash = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: false),
                    PreviousTokenHash = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: true),
                    RotatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    LastUsedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    ExpiresAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    DeviceLabel = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: false),
                    IpPrefix = table.Column<string>(type: "varchar(16)", maxLength: 16, nullable: true),
                    RevokedAt = table.Column<DateTime>(type: "datetime(6)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_user_sessions", x => x.Id);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "UserOnboardingStates",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "char(36)", nullable: false),
                    UserId = table.Column<Guid>(type: "char(36)", nullable: false),
                    Role = table.Column<string>(type: "varchar(20)", maxLength: 20, nullable: false),
                    HasCompletedTour = table.Column<bool>(type: "tinyint(1)", nullable: false),
                    CompletedAt = table.Column<DateTime>(type: "datetime(6)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_UserOnboardingStates", x => x.Id);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "webhook_deliveries",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "char(36)", nullable: false),
                    WebhookEndpointId = table.Column<Guid>(type: "char(36)", nullable: false),
                    EventType = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: false),
                    ResourceId = table.Column<Guid>(type: "char(36)", nullable: false),
                    ResponseStatusCode = table.Column<int>(type: "int", nullable: true),
                    Succeeded = table.Column<bool>(type: "tinyint(1)", nullable: false),
                    ErrorMessage = table.Column<string>(type: "varchar(1000)", maxLength: 1000, nullable: true),
                    AttemptedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    StudioId = table.Column<Guid>(type: "char(36)", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    DeletedAt = table.Column<DateTime>(type: "datetime(6)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_webhook_deliveries", x => x.Id);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "webhook_endpoints",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "char(36)", nullable: false),
                    Url = table.Column<string>(type: "varchar(2048)", maxLength: 2048, nullable: false),
                    EncryptedSecret = table.Column<string>(type: "varchar(512)", maxLength: 512, nullable: false),
                    IsActive = table.Column<bool>(type: "tinyint(1)", nullable: false),
                    ConsecutiveFailureCount = table.Column<int>(type: "int", nullable: false),
                    LastDeliveryAt = table.Column<DateTime>(type: "datetime(6)", nullable: true),
                    LastDeliverySucceeded = table.Column<bool>(type: "tinyint(1)", nullable: true),
                    StudioId = table.Column<Guid>(type: "char(36)", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    DeletedAt = table.Column<DateTime>(type: "datetime(6)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_webhook_endpoints", x => x.Id);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "ArtistSchedules",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "char(36)", nullable: false),
                    ArtistId = table.Column<Guid>(type: "char(36)", nullable: false),
                    DayOfWeek = table.Column<int>(type: "int", nullable: false),
                    StartTime = table.Column<TimeSpan>(type: "time(6)", nullable: false),
                    EndTime = table.Column<TimeSpan>(type: "time(6)", nullable: false),
                    IsAvailable = table.Column<bool>(type: "tinyint(1)", nullable: false),
                    StudioId = table.Column<Guid>(type: "char(36)", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    DeletedAt = table.Column<DateTime>(type: "datetime(6)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ArtistSchedules", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ArtistSchedules_artists_ArtistId",
                        column: x => x.ArtistId,
                        principalTable: "artists",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "ArtistTimeOffs",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "char(36)", nullable: false),
                    ArtistId = table.Column<Guid>(type: "char(36)", nullable: false),
                    StartDate = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    EndDate = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    Reason = table.Column<string>(type: "varchar(500)", maxLength: 500, nullable: false),
                    StudioId = table.Column<Guid>(type: "char(36)", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    DeletedAt = table.Column<DateTime>(type: "datetime(6)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ArtistTimeOffs", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ArtistTimeOffs_artists_ArtistId",
                        column: x => x.ArtistId,
                        principalTable: "artists",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "booth_rent_schedules",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "char(36)", nullable: false),
                    ArtistId = table.Column<Guid>(type: "char(36)", nullable: false),
                    AmountFixed = table.Column<decimal>(type: "decimal(18,4)", nullable: false),
                    Frequency = table.Column<string>(type: "varchar(20)", maxLength: 20, nullable: false),
                    NextChargeDate = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    IsActive = table.Column<bool>(type: "tinyint(1)", nullable: false),
                    StudioId = table.Column<Guid>(type: "char(36)", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    DeletedAt = table.Column<DateTime>(type: "datetime(6)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_booth_rent_schedules", x => x.Id);
                    table.ForeignKey(
                        name: "fk_booth_rent_schedules_artists",
                        column: x => x.ArtistId,
                        principalTable: "artists",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "clients",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "char(36)", nullable: false),
                    UserId = table.Column<Guid>(type: "char(36)", nullable: true),
                    FirstName = table.Column<string>(type: "varchar(100)", maxLength: 100, nullable: false),
                    LastName = table.Column<string>(type: "varchar(100)", maxLength: 100, nullable: false),
                    Email = table.Column<string>(type: "varchar(256)", maxLength: 256, nullable: false),
                    Phone = table.Column<string>(type: "varchar(20)", maxLength: 20, nullable: true),
                    SmsOptOut = table.Column<bool>(type: "tinyint(1)", nullable: false, defaultValue: false),
                    MarketingOptIn = table.Column<bool>(type: "tinyint(1)", nullable: false, defaultValue: false),
                    ArtistId = table.Column<Guid>(type: "char(36)", nullable: true),
                    ErasureRequestedAt = table.Column<DateTime>(type: "datetime(6)", nullable: true),
                    ArchivedAt = table.Column<DateTime>(type: "datetime(6)", nullable: true),
                    StudioId = table.Column<Guid>(type: "char(36)", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    DeletedAt = table.Column<DateTime>(type: "datetime(6)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_clients", x => x.Id);
                    table.ForeignKey(
                        name: "fk_clients_artists",
                        column: x => x.ArtistId,
                        principalTable: "artists",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "InstagramConnections",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "char(36)", nullable: false),
                    ArtistId = table.Column<Guid>(type: "char(36)", nullable: false),
                    InstagramUserId = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: false),
                    InstagramAccountId = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: true),
                    Username = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: false),
                    EncryptedToken = table.Column<string>(type: "TEXT", nullable: false),
                    TokenExpiresAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    LastSyncedAt = table.Column<DateTime>(type: "datetime(6)", nullable: true),
                    IsActive = table.Column<bool>(type: "tinyint(1)", nullable: false),
                    StudioId = table.Column<Guid>(type: "char(36)", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    DeletedAt = table.Column<DateTime>(type: "datetime(6)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_InstagramConnections", x => x.Id);
                    table.ForeignKey(
                        name: "FK_InstagramConnections_artists_ArtistId",
                        column: x => x.ArtistId,
                        principalTable: "artists",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "InstagramPosts",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "char(36)", nullable: false),
                    ArtistId = table.Column<Guid>(type: "char(36)", nullable: false),
                    InstagramMediaId = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: false),
                    MediaUrl = table.Column<string>(type: "varchar(2048)", maxLength: 2048, nullable: false),
                    ThumbnailUrl = table.Column<string>(type: "varchar(2048)", maxLength: 2048, nullable: true),
                    Caption = table.Column<string>(type: "varchar(2200)", maxLength: 2200, nullable: true),
                    MediaType = table.Column<string>(type: "varchar(32)", maxLength: 32, nullable: false),
                    PostedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    IsVisible = table.Column<bool>(type: "tinyint(1)", nullable: false),
                    StudioId = table.Column<Guid>(type: "char(36)", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    DeletedAt = table.Column<DateTime>(type: "datetime(6)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_InstagramPosts", x => x.Id);
                    table.ForeignKey(
                        name: "FK_InstagramPosts_artists_ArtistId",
                        column: x => x.ArtistId,
                        principalTable: "artists",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "PortfolioImages",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "char(36)", nullable: false),
                    ArtistId = table.Column<Guid>(type: "char(36)", nullable: false),
                    ImageUrl = table.Column<string>(type: "varchar(2048)", maxLength: 2048, nullable: false),
                    Style = table.Column<string>(type: "varchar(50)", maxLength: 50, nullable: true),
                    Category = table.Column<string>(type: "varchar(20)", maxLength: 20, nullable: true),
                    StudioId = table.Column<Guid>(type: "char(36)", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    DeletedAt = table.Column<DateTime>(type: "datetime(6)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_PortfolioImages", x => x.Id);
                    table.ForeignKey(
                        name: "FK_PortfolioImages_artists_ArtistId",
                        column: x => x.ArtistId,
                        principalTable: "artists",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "AspNetRoleClaims",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("MySQL:ValueGenerationStrategy", MySQLValueGenerationStrategy.IdentityColumn),
                    RoleId = table.Column<string>(type: "varchar(255)", nullable: false),
                    ClaimType = table.Column<string>(type: "longtext", nullable: true),
                    ClaimValue = table.Column<string>(type: "longtext", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AspNetRoleClaims", x => x.Id);
                    table.ForeignKey(
                        name: "FK_AspNetRoleClaims_AspNetRoles_RoleId",
                        column: x => x.RoleId,
                        principalTable: "AspNetRoles",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "AspNetUserClaims",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("MySQL:ValueGenerationStrategy", MySQLValueGenerationStrategy.IdentityColumn),
                    UserId = table.Column<string>(type: "varchar(255)", nullable: false),
                    ClaimType = table.Column<string>(type: "longtext", nullable: true),
                    ClaimValue = table.Column<string>(type: "longtext", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AspNetUserClaims", x => x.Id);
                    table.ForeignKey(
                        name: "FK_AspNetUserClaims_AspNetUsers_UserId",
                        column: x => x.UserId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "AspNetUserLogins",
                columns: table => new
                {
                    LoginProvider = table.Column<string>(type: "varchar(255)", nullable: false),
                    ProviderKey = table.Column<string>(type: "varchar(255)", nullable: false),
                    ProviderDisplayName = table.Column<string>(type: "longtext", nullable: true),
                    UserId = table.Column<string>(type: "varchar(255)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AspNetUserLogins", x => new { x.LoginProvider, x.ProviderKey });
                    table.ForeignKey(
                        name: "FK_AspNetUserLogins_AspNetUsers_UserId",
                        column: x => x.UserId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "AspNetUserRoles",
                columns: table => new
                {
                    UserId = table.Column<string>(type: "varchar(255)", nullable: false),
                    RoleId = table.Column<string>(type: "varchar(255)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AspNetUserRoles", x => new { x.UserId, x.RoleId });
                    table.ForeignKey(
                        name: "FK_AspNetUserRoles_AspNetRoles_RoleId",
                        column: x => x.RoleId,
                        principalTable: "AspNetRoles",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_AspNetUserRoles_AspNetUsers_UserId",
                        column: x => x.UserId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "AspNetUserTokens",
                columns: table => new
                {
                    UserId = table.Column<string>(type: "varchar(255)", nullable: false),
                    LoginProvider = table.Column<string>(type: "varchar(255)", nullable: false),
                    Name = table.Column<string>(type: "varchar(255)", nullable: false),
                    Value = table.Column<string>(type: "longtext", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AspNetUserTokens", x => new { x.UserId, x.LoginProvider, x.Name });
                    table.ForeignKey(
                        name: "FK_AspNetUserTokens_AspNetUsers_UserId",
                        column: x => x.UserId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "BookingDraftAttachments",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "char(36)", nullable: false),
                    DraftId = table.Column<Guid>(type: "char(36)", nullable: false),
                    ImageUrl = table.Column<string>(type: "varchar(2048)", maxLength: 2048, nullable: false),
                    Category = table.Column<string>(type: "varchar(16)", maxLength: 16, nullable: false, defaultValue: "Reference"),
                    StudioId = table.Column<Guid>(type: "char(36)", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    DeletedAt = table.Column<DateTime>(type: "datetime(6)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_BookingDraftAttachments", x => x.Id);
                    table.ForeignKey(
                        name: "FK_BookingDraftAttachments_BookingDrafts_DraftId",
                        column: x => x.DraftId,
                        principalTable: "BookingDrafts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "campaign_recipients",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "char(36)", nullable: false),
                    CampaignId = table.Column<Guid>(type: "char(36)", nullable: false),
                    ClientId = table.Column<Guid>(type: "char(36)", nullable: false),
                    Status = table.Column<string>(type: "varchar(16)", maxLength: 16, nullable: false, defaultValue: "Sent"),
                    SentAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    StudioId = table.Column<Guid>(type: "char(36)", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    DeletedAt = table.Column<DateTime>(type: "datetime(6)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_campaign_recipients", x => x.Id);
                    table.ForeignKey(
                        name: "fk_campaign_recipients_campaigns",
                        column: x => x.CampaignId,
                        principalTable: "campaigns",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "chat_messages",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "char(36)", nullable: false),
                    ConversationId = table.Column<Guid>(type: "char(36)", nullable: false),
                    SenderUserId = table.Column<Guid>(type: "char(36)", nullable: false),
                    SenderRole = table.Column<string>(type: "varchar(20)", maxLength: 20, nullable: false),
                    Body = table.Column<string>(type: "varchar(2000)", maxLength: 2000, nullable: false),
                    ReadAt = table.Column<DateTime>(type: "datetime(6)", nullable: true),
                    AppointmentId = table.Column<Guid>(type: "char(36)", nullable: true),
                    StudioId = table.Column<Guid>(type: "char(36)", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    DeletedAt = table.Column<DateTime>(type: "datetime(6)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_chat_messages", x => x.Id);
                    table.ForeignKey(
                        name: "FK_chat_messages_conversations_ConversationId",
                        column: x => x.ConversationId,
                        principalTable: "conversations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "FeedbackMessages",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "char(36)", nullable: false),
                    FeedbackReportId = table.Column<Guid>(type: "char(36)", nullable: false),
                    AuthorUserId = table.Column<Guid>(type: "char(36)", nullable: false),
                    AuthorRole = table.Column<string>(type: "varchar(20)", maxLength: 20, nullable: false),
                    Body = table.Column<string>(type: "varchar(2000)", maxLength: 2000, nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_FeedbackMessages", x => x.Id);
                    table.ForeignKey(
                        name: "FK_FeedbackMessages_FeedbackReports_FeedbackReportId",
                        column: x => x.FeedbackReportId,
                        principalTable: "FeedbackReports",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "plan_prices",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "char(36)", nullable: false),
                    PlanId = table.Column<Guid>(type: "char(36)", nullable: false),
                    Interval = table.Column<string>(type: "varchar(32)", maxLength: 32, nullable: false),
                    Price = table.Column<decimal>(type: "decimal(18,2)", nullable: false),
                    IsActive = table.Column<bool>(type: "tinyint(1)", nullable: false, defaultValue: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_plan_prices", x => x.Id);
                    table.ForeignKey(
                        name: "fk_plan_prices_plans",
                        column: x => x.PlanId,
                        principalTable: "plans",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "pok_subscription_plans",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "char(36)", nullable: false),
                    PlanId = table.Column<Guid>(type: "char(36)", nullable: false),
                    BillingInterval = table.Column<string>(type: "varchar(32)", maxLength: 32, nullable: false),
                    Currency = table.Column<string>(type: "varchar(3)", maxLength: 3, nullable: false),
                    Amount = table.Column<decimal>(type: "decimal(10,2)", precision: 10, scale: 2, nullable: false),
                    TotalCycles = table.Column<int>(type: "int", nullable: true),
                    IsFounding = table.Column<bool>(type: "tinyint(1)", nullable: false),
                    IsLaunchOffer = table.Column<bool>(type: "tinyint(1)", nullable: false),
                    PokMerchantId = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: false),
                    PokPlanId = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: false),
                    WebhookSecretPath = table.Column<string>(type: "varchar(255)", maxLength: 255, nullable: false),
                    IsActive = table.Column<bool>(type: "tinyint(1)", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    ArchivedAt = table.Column<DateTime>(type: "datetime(6)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_pok_subscription_plans", x => x.Id);
                    table.ForeignKey(
                        name: "fk_pok_subscription_plans_plans",
                        column: x => x.PlanId,
                        principalTable: "plans",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "referral_codes",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "char(36)", nullable: false),
                    StudioId = table.Column<Guid>(type: "char(36)", nullable: false),
                    Code = table.Column<string>(type: "varchar(8)", maxLength: 8, nullable: false),
                    IsActive = table.Column<bool>(type: "tinyint(1)", nullable: false),
                    IsSingleUse = table.Column<bool>(type: "tinyint(1)", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    ExpiresAt = table.Column<DateTime>(type: "datetime(6)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_referral_codes", x => x.Id);
                    table.ForeignKey(
                        name: "FK_referral_codes_studios_StudioId",
                        column: x => x.StudioId,
                        principalTable: "studios",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "studio_join_invites",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "char(36)", nullable: false),
                    StudioId = table.Column<Guid>(type: "char(36)", nullable: false),
                    InvitedEmail = table.Column<string>(type: "varchar(256)", maxLength: 256, nullable: false),
                    FirstName = table.Column<string>(type: "varchar(100)", maxLength: 100, nullable: false),
                    LastName = table.Column<string>(type: "varchar(100)", maxLength: 100, nullable: false),
                    Specializations = table.Column<string>(type: "json", nullable: false),
                    HourlyRate = table.Column<decimal>(type: "decimal(18,4)", nullable: true),
                    Status = table.Column<string>(type: "varchar(20)", maxLength: 20, nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    ExpiresAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    RespondedAt = table.Column<DateTime>(type: "datetime(6)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_studio_join_invites", x => x.Id);
                    table.ForeignKey(
                        name: "FK_studio_join_invites_studios_StudioId",
                        column: x => x.StudioId,
                        principalTable: "studios",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "booth_rent_charges",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "char(36)", nullable: false),
                    BoothRentScheduleId = table.Column<Guid>(type: "char(36)", nullable: false),
                    ArtistId = table.Column<Guid>(type: "char(36)", nullable: false),
                    Amount = table.Column<decimal>(type: "decimal(18,4)", nullable: false),
                    Currency = table.Column<string>(type: "varchar(3)", maxLength: 3, nullable: false),
                    ChargedDate = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    IsSettled = table.Column<bool>(type: "tinyint(1)", nullable: false),
                    SettledAt = table.Column<DateTime>(type: "datetime(6)", nullable: true),
                    SettledNote = table.Column<string>(type: "varchar(500)", maxLength: 500, nullable: true),
                    StudioId = table.Column<Guid>(type: "char(36)", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    DeletedAt = table.Column<DateTime>(type: "datetime(6)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_booth_rent_charges", x => x.Id);
                    table.ForeignKey(
                        name: "fk_booth_rent_charges_artists",
                        column: x => x.ArtistId,
                        principalTable: "artists",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_booth_rent_charges_schedules",
                        column: x => x.BoothRentScheduleId,
                        principalTable: "booth_rent_schedules",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "appointments",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "char(36)", nullable: false),
                    ArtistId = table.Column<Guid>(type: "char(36)", nullable: true),
                    ClientId = table.Column<Guid>(type: "char(36)", nullable: false),
                    ServiceId = table.Column<Guid>(type: "char(36)", nullable: true),
                    Date = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    EndDate = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    DurationMinutes = table.Column<int>(type: "int", nullable: false),
                    Status = table.Column<string>(type: "varchar(32)", maxLength: 32, nullable: false),
                    DepositStatus = table.Column<string>(type: "varchar(32)", maxLength: 32, nullable: false),
                    BookedByClient = table.Column<bool>(type: "tinyint(1)", nullable: false),
                    DepositAmount = table.Column<decimal>(type: "decimal(18,4)", nullable: false),
                    Notes = table.Column<string>(type: "varchar(2000)", maxLength: 2000, nullable: true),
                    CancellationReason = table.Column<string>(type: "varchar(32)", maxLength: 32, nullable: true),
                    AftercareSentAt = table.Column<DateTime>(type: "datetime(6)", nullable: true),
                    ReminderJobId48h = table.Column<string>(type: "varchar(128)", maxLength: 128, nullable: true),
                    ReminderJobId24h = table.Column<string>(type: "varchar(128)", maxLength: 128, nullable: true),
                    StudioId = table.Column<Guid>(type: "char(36)", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    DeletedAt = table.Column<DateTime>(type: "datetime(6)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_appointments", x => x.Id);
                    table.ForeignKey(
                        name: "fk_appointments_artists",
                        column: x => x.ArtistId,
                        principalTable: "artists",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_appointments_clients",
                        column: x => x.ClientId,
                        principalTable: "clients",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_appointments_services",
                        column: x => x.ServiceId,
                        principalTable: "services",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "client_profiles",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "char(36)", nullable: false),
                    ClientId = table.Column<Guid>(type: "char(36)", nullable: false),
                    DateOfBirth = table.Column<DateOnly>(type: "date", nullable: true),
                    MedicalNotes = table.Column<string>(type: "varchar(4000)", maxLength: 4000, nullable: true),
                    Allergies = table.Column<string>(type: "varchar(1000)", maxLength: 1000, nullable: true),
                    body_map = table.Column<string>(type: "json", nullable: false),
                    AllowCrossTenantRead = table.Column<bool>(type: "tinyint(1)", nullable: false, defaultValue: false),
                    CrossTenantOptInAt = table.Column<DateTime>(type: "datetime(6)", nullable: true),
                    CrossTenantConsentTemplateId = table.Column<Guid>(type: "char(36)", nullable: true),
                    CrossTenantConsentSnapshot = table.Column<string>(type: "longtext", nullable: true),
                    StudioId = table.Column<Guid>(type: "char(36)", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    DeletedAt = table.Column<DateTime>(type: "datetime(6)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_client_profiles", x => x.Id);
                    table.ForeignKey(
                        name: "fk_client_profiles_clients",
                        column: x => x.ClientId,
                        principalTable: "clients",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "designs",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "char(36)", nullable: false),
                    ClientId = table.Column<Guid>(type: "char(36)", nullable: true),
                    ArtistId = table.Column<Guid>(type: "char(36)", nullable: false),
                    Title = table.Column<string>(type: "varchar(200)", maxLength: 200, nullable: false),
                    Description = table.Column<string>(type: "varchar(2000)", maxLength: 2000, nullable: true),
                    IsCatalogItem = table.Column<bool>(type: "tinyint(1)", nullable: false),
                    Price = table.Column<decimal>(type: "decimal(18,4)", nullable: true),
                    StudioId = table.Column<Guid>(type: "char(36)", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    DeletedAt = table.Column<DateTime>(type: "datetime(6)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_designs", x => x.Id);
                    table.ForeignKey(
                        name: "fk_designs_artists",
                        column: x => x.ArtistId,
                        principalTable: "artists",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_designs_clients",
                        column: x => x.ClientId,
                        principalTable: "clients",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "intake_forms",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "char(36)", nullable: false),
                    ClientId = table.Column<Guid>(type: "char(36)", nullable: false),
                    AppointmentId = table.Column<Guid>(type: "char(36)", nullable: true),
                    FormData = table.Column<string>(type: "longtext", nullable: false),
                    FileUrl = table.Column<string>(type: "varchar(1000)", maxLength: 1000, nullable: true),
                    SubmittedAt = table.Column<DateTime>(type: "datetime(6)", nullable: true),
                    ConsentTemplateId = table.Column<Guid>(type: "char(36)", nullable: true),
                    ConsentTextSnapshot = table.Column<string>(type: "longtext", nullable: true),
                    ConsentedAt = table.Column<DateTime>(type: "datetime(6)", nullable: true),
                    StudioId = table.Column<Guid>(type: "char(36)", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    DeletedAt = table.Column<DateTime>(type: "datetime(6)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_intake_forms", x => x.Id);
                    table.ForeignKey(
                        name: "fk_intake_forms_clients",
                        column: x => x.ClientId,
                        principalTable: "clients",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "package_purchases",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "char(36)", nullable: false),
                    PackageId = table.Column<Guid>(type: "char(36)", nullable: false),
                    ClientId = table.Column<Guid>(type: "char(36)", nullable: false),
                    SessionsRemaining = table.Column<int>(type: "int", nullable: false),
                    Amount = table.Column<decimal>(type: "decimal(18,4)", nullable: false),
                    Currency = table.Column<string>(type: "varchar(3)", maxLength: 3, nullable: false),
                    ProviderReferenceId = table.Column<string>(type: "varchar(255)", maxLength: 255, nullable: false),
                    ClientToken = table.Column<string>(type: "varchar(500)", maxLength: 500, nullable: true),
                    Provider = table.Column<string>(type: "varchar(32)", maxLength: 32, nullable: false),
                    ConfirmedAt = table.Column<DateTime>(type: "datetime(6)", nullable: true),
                    ReferenceCurrency = table.Column<string>(type: "varchar(3)", maxLength: 3, nullable: true),
                    ReferenceRate = table.Column<decimal>(type: "decimal(18,6)", nullable: true),
                    ReferenceRateDate = table.Column<DateOnly>(type: "date", nullable: true),
                    ReferenceRateSource = table.Column<string>(type: "varchar(20)", maxLength: 20, nullable: true),
                    ReferenceAmount = table.Column<decimal>(type: "decimal(18,4)", nullable: true),
                    StudioId = table.Column<Guid>(type: "char(36)", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    DeletedAt = table.Column<DateTime>(type: "datetime(6)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_package_purchases", x => x.Id);
                    table.ForeignKey(
                        name: "fk_package_purchases_clients",
                        column: x => x.ClientId,
                        principalTable: "clients",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_package_purchases_packages",
                        column: x => x.PackageId,
                        principalTable: "packages",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "saved_payment_methods",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "char(36)", nullable: false),
                    ClientId = table.Column<Guid>(type: "char(36)", nullable: false),
                    Provider = table.Column<string>(type: "varchar(20)", maxLength: 20, nullable: false),
                    ProviderCardTokenId = table.Column<string>(type: "varchar(200)", maxLength: 200, nullable: false),
                    CardBrand = table.Column<string>(type: "varchar(30)", maxLength: 30, nullable: true),
                    MaskedPan = table.Column<string>(type: "varchar(30)", maxLength: 30, nullable: true),
                    ExpiryMonth = table.Column<string>(type: "varchar(2)", maxLength: 2, nullable: true),
                    ExpiryYear = table.Column<string>(type: "varchar(4)", maxLength: 4, nullable: true),
                    IsDefault = table.Column<bool>(type: "tinyint(1)", nullable: false),
                    StudioId = table.Column<Guid>(type: "char(36)", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    DeletedAt = table.Column<DateTime>(type: "datetime(6)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_saved_payment_methods", x => x.Id);
                    table.ForeignKey(
                        name: "fk_saved_payment_methods_clients",
                        column: x => x.ClientId,
                        principalTable: "clients",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "tattoo_records",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "char(36)", nullable: false),
                    ClientId = table.Column<Guid>(type: "char(36)", nullable: false),
                    ArtistId = table.Column<Guid>(type: "char(36)", nullable: false),
                    AppointmentId = table.Column<Guid>(type: "char(36)", nullable: true),
                    Description = table.Column<string>(type: "varchar(2000)", maxLength: 2000, nullable: false),
                    BodyLocation = table.Column<string>(type: "varchar(200)", maxLength: 200, nullable: false),
                    PhotoUrls = table.Column<string>(type: "json", nullable: false),
                    CompletedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    StudioId = table.Column<Guid>(type: "char(36)", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    DeletedAt = table.Column<DateTime>(type: "datetime(6)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_tattoo_records", x => x.Id);
                    table.ForeignKey(
                        name: "fk_tattoo_records_artists",
                        column: x => x.ArtistId,
                        principalTable: "artists",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_tattoo_records_clients",
                        column: x => x.ClientId,
                        principalTable: "clients",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "waitlist_entries",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "char(36)", nullable: false),
                    ArtistId = table.Column<Guid>(type: "char(36)", nullable: true),
                    ClientId = table.Column<Guid>(type: "char(36)", nullable: true),
                    GuestName = table.Column<string>(type: "varchar(200)", maxLength: 200, nullable: true),
                    GuestEmail = table.Column<string>(type: "varchar(320)", maxLength: 320, nullable: true),
                    GuestPhone = table.Column<string>(type: "varchar(50)", maxLength: 50, nullable: true),
                    PreferredDateFrom = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    PreferredDateTo = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    Status = table.Column<string>(type: "varchar(20)", maxLength: 20, nullable: false),
                    NotifiedAt = table.Column<DateTime>(type: "datetime(6)", nullable: true),
                    NotifiedSlotStart = table.Column<DateTime>(type: "datetime(6)", nullable: true),
                    NotifiedArtistId = table.Column<Guid>(type: "char(36)", nullable: true),
                    NotifiedSlotDurationMinutes = table.Column<int>(type: "int", nullable: true),
                    Notes = table.Column<string>(type: "varchar(1000)", maxLength: 1000, nullable: true),
                    StudioId = table.Column<Guid>(type: "char(36)", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    DeletedAt = table.Column<DateTime>(type: "datetime(6)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_waitlist_entries", x => x.Id);
                    table.ForeignKey(
                        name: "fk_waitlist_entries_artists",
                        column: x => x.ArtistId,
                        principalTable: "artists",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_waitlist_entries_clients",
                        column: x => x.ClientId,
                        principalTable: "clients",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "SavedPortfolioImages",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "char(36)", nullable: false),
                    UserId = table.Column<Guid>(type: "char(36)", nullable: false),
                    PortfolioImageId = table.Column<Guid>(type: "char(36)", nullable: false),
                    SavedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SavedPortfolioImages", x => x.Id);
                    table.ForeignKey(
                        name: "FK_SavedPortfolioImages_PortfolioImages_PortfolioImageId",
                        column: x => x.PortfolioImageId,
                        principalTable: "PortfolioImages",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "subscriptions",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "char(36)", nullable: false),
                    StudioId = table.Column<Guid>(type: "char(36)", nullable: false),
                    PlanId = table.Column<Guid>(type: "char(36)", nullable: true),
                    BillingInterval = table.Column<string>(type: "varchar(32)", maxLength: 32, nullable: false, defaultValue: "Monthly"),
                    PendingPlanId = table.Column<Guid>(type: "char(36)", nullable: true),
                    PendingBillingInterval = table.Column<string>(type: "varchar(32)", maxLength: 32, nullable: true),
                    Status = table.Column<string>(type: "varchar(32)", maxLength: 32, nullable: false),
                    CancelAtPeriodEnd = table.Column<bool>(type: "tinyint(1)", nullable: false),
                    TrialExpiresAt = table.Column<DateTime>(type: "datetime(6)", nullable: true),
                    TrialWarningSentFor = table.Column<DateTime>(type: "datetime(6)", nullable: true),
                    CurrentPeriodEnd = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    GracePeriodEnd = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    PokSubscriptionId = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: true),
                    PokMerchantId = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: true),
                    PokSubscriptionPlanId = table.Column<Guid>(type: "char(36)", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    PastDueSince = table.Column<DateTime>(type: "datetime(6)", nullable: true),
                    PokNextRetryAt = table.Column<DateTime>(type: "datetime(6)", nullable: true),
                    DunningExcludedManually = table.Column<bool>(type: "tinyint(1)", nullable: false),
                    BilledUnitAmount = table.Column<decimal>(type: "decimal(10,2)", nullable: true),
                    BilledQuantity = table.Column<int>(type: "int", nullable: true),
                    BilledCurrency = table.Column<string>(type: "varchar(3)", maxLength: 3, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_subscriptions", x => x.Id);
                    table.ForeignKey(
                        name: "fk_subscriptions_pending_plans",
                        column: x => x.PendingPlanId,
                        principalTable: "plans",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_subscriptions_plans",
                        column: x => x.PlanId,
                        principalTable: "plans",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_subscriptions_pok_subscription_plans",
                        column: x => x.PokSubscriptionPlanId,
                        principalTable: "pok_subscription_plans",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_subscriptions_studios",
                        column: x => x.StudioId,
                        principalTable: "studios",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "referral_redemptions",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "char(36)", nullable: false),
                    ReferralCodeId = table.Column<Guid>(type: "char(36)", nullable: false),
                    NewStudioId = table.Column<Guid>(type: "char(36)", nullable: false),
                    RedeemedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    DiscountApplied = table.Column<bool>(type: "tinyint(1)", nullable: false),
                    ReferrerRewardApplied = table.Column<bool>(type: "tinyint(1)", nullable: false, defaultValue: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_referral_redemptions", x => x.Id);
                    table.ForeignKey(
                        name: "FK_referral_redemptions_referral_codes_ReferralCodeId",
                        column: x => x.ReferralCodeId,
                        principalTable: "referral_codes",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "AppointmentAttachments",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "char(36)", nullable: false),
                    AppointmentId = table.Column<Guid>(type: "char(36)", nullable: false),
                    ImageUrl = table.Column<string>(type: "varchar(2048)", maxLength: 2048, nullable: false),
                    UploadedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    Category = table.Column<string>(type: "varchar(16)", maxLength: 16, nullable: false, defaultValue: "Reference"),
                    StudioId = table.Column<Guid>(type: "char(36)", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    DeletedAt = table.Column<DateTime>(type: "datetime(6)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_AppointmentAttachments", x => x.Id);
                    table.ForeignKey(
                        name: "FK_AppointmentAttachments_appointments_AppointmentId",
                        column: x => x.AppointmentId,
                        principalTable: "appointments",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "booking_intakes",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "char(36)", nullable: false),
                    AppointmentId = table.Column<Guid>(type: "char(36)", nullable: false),
                    TattooDescription = table.Column<string>(type: "varchar(4000)", maxLength: 4000, nullable: false),
                    Style = table.Column<string>(type: "varchar(50)", maxLength: 50, nullable: true),
                    SafetyNotes = table.Column<string>(type: "varchar(4000)", maxLength: 4000, nullable: true),
                    desired_placement = table.Column<string>(type: "json", nullable: false),
                    ReferralSource = table.Column<string>(type: "varchar(32)", maxLength: 32, nullable: true),
                    ReferralSourceOther = table.Column<string>(type: "varchar(200)", maxLength: 200, nullable: true),
                    StudioId = table.Column<Guid>(type: "char(36)", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    DeletedAt = table.Column<DateTime>(type: "datetime(6)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_booking_intakes", x => x.Id);
                    table.ForeignKey(
                        name: "fk_booking_intakes_appointments",
                        column: x => x.AppointmentId,
                        principalTable: "appointments",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "consent_forms",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "char(36)", nullable: false),
                    ClientId = table.Column<Guid>(type: "char(36)", nullable: false),
                    AppointmentId = table.Column<Guid>(type: "char(36)", nullable: false),
                    FileUrl = table.Column<string>(type: "varchar(1000)", maxLength: 1000, nullable: true),
                    SignedAt = table.Column<DateTime>(type: "datetime(6)", nullable: true),
                    SignatureData = table.Column<string>(type: "varchar(5000)", maxLength: 5000, nullable: true),
                    ConsentTemplateId = table.Column<Guid>(type: "char(36)", nullable: true),
                    ConsentTextSnapshot = table.Column<string>(type: "longtext", nullable: true),
                    StudioId = table.Column<Guid>(type: "char(36)", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    DeletedAt = table.Column<DateTime>(type: "datetime(6)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_consent_forms", x => x.Id);
                    table.ForeignKey(
                        name: "fk_consent_forms_appointments",
                        column: x => x.AppointmentId,
                        principalTable: "appointments",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_consent_forms_clients",
                        column: x => x.ClientId,
                        principalTable: "clients",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "manual_reminders",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "char(36)", nullable: false),
                    ArtistId = table.Column<Guid>(type: "char(36)", nullable: false),
                    AppointmentId = table.Column<Guid>(type: "char(36)", nullable: true),
                    ClientId = table.Column<Guid>(type: "char(36)", nullable: true),
                    RecipientName = table.Column<string>(type: "varchar(200)", maxLength: 200, nullable: false),
                    RecipientPhone = table.Column<string>(type: "varchar(20)", maxLength: 20, nullable: false),
                    Message = table.Column<string>(type: "varchar(320)", maxLength: 320, nullable: true),
                    ScheduledFor = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    Status = table.Column<string>(type: "varchar(32)", maxLength: 32, nullable: false),
                    JobId = table.Column<string>(type: "varchar(100)", maxLength: 100, nullable: true),
                    SentAt = table.Column<DateTime>(type: "datetime(6)", nullable: true),
                    FailureReason = table.Column<string>(type: "varchar(32)", maxLength: 32, nullable: true),
                    SendAttemptedAt = table.Column<DateTime>(type: "datetime(6)", nullable: true),
                    StudioId = table.Column<Guid>(type: "char(36)", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    DeletedAt = table.Column<DateTime>(type: "datetime(6)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_manual_reminders", x => x.Id);
                    table.ForeignKey(
                        name: "fk_manual_reminders_appointments",
                        column: x => x.AppointmentId,
                        principalTable: "appointments",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_manual_reminders_artists",
                        column: x => x.ArtistId,
                        principalTable: "artists",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_manual_reminders_clients",
                        column: x => x.ClientId,
                        principalTable: "clients",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "payments",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "char(36)", nullable: false),
                    AppointmentId = table.Column<Guid>(type: "char(36)", nullable: false),
                    ClientId = table.Column<Guid>(type: "char(36)", nullable: false),
                    Amount = table.Column<decimal>(type: "decimal(18,4)", nullable: false),
                    Status = table.Column<string>(type: "varchar(32)", maxLength: 32, nullable: false),
                    Method = table.Column<string>(type: "varchar(10)", maxLength: 10, nullable: false),
                    ProviderReferenceId = table.Column<string>(type: "varchar(255)", maxLength: 255, nullable: true),
                    ClientToken = table.Column<string>(type: "varchar(500)", maxLength: 500, nullable: true),
                    Provider = table.Column<string>(type: "varchar(32)", maxLength: 32, nullable: false),
                    Currency = table.Column<string>(type: "varchar(3)", maxLength: 3, nullable: false),
                    HoldExpiresAt = table.Column<DateTime>(type: "datetime(6)", nullable: true),
                    ProviderCheckedAt = table.Column<DateTime>(type: "datetime(6)", nullable: true),
                    ProviderStatusAtCheck = table.Column<string>(type: "varchar(16)", maxLength: 16, nullable: true),
                    CashNote = table.Column<string>(type: "varchar(500)", maxLength: 500, nullable: true),
                    CashConfirmedByUserId = table.Column<Guid>(type: "char(36)", nullable: true),
                    PaidAt = table.Column<DateTime>(type: "datetime(6)", nullable: true),
                    RefundedAmount = table.Column<decimal>(type: "decimal(18,4)", nullable: true),
                    ReferenceCurrency = table.Column<string>(type: "varchar(3)", maxLength: 3, nullable: true),
                    ReferenceRate = table.Column<decimal>(type: "decimal(18,6)", nullable: true),
                    ReferenceRateDate = table.Column<DateOnly>(type: "date", nullable: true),
                    ReferenceRateSource = table.Column<string>(type: "varchar(20)", maxLength: 20, nullable: true),
                    ReferenceAmount = table.Column<decimal>(type: "decimal(18,4)", nullable: true),
                    StudioId = table.Column<Guid>(type: "char(36)", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    DeletedAt = table.Column<DateTime>(type: "datetime(6)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_payments", x => x.Id);
                    table.ForeignKey(
                        name: "fk_payments_appointments",
                        column: x => x.AppointmentId,
                        principalTable: "appointments",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_payments_clients",
                        column: x => x.ClientId,
                        principalTable: "clients",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "Reviews",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "char(36)", nullable: false),
                    StudioId = table.Column<Guid>(type: "char(36)", nullable: true),
                    ArtistId = table.Column<Guid>(type: "char(36)", nullable: true),
                    PortfolioImageId = table.Column<Guid>(type: "char(36)", nullable: true),
                    AppointmentId = table.Column<Guid>(type: "char(36)", nullable: true),
                    AuthorUserId = table.Column<Guid>(type: "char(36)", nullable: false),
                    AuthorName = table.Column<string>(type: "varchar(200)", maxLength: 200, nullable: false),
                    Rating = table.Column<int>(type: "int", nullable: false),
                    Body = table.Column<string>(type: "varchar(2000)", maxLength: 2000, nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    OwnerResponse = table.Column<string>(type: "longtext", nullable: true),
                    OwnerResponseAt = table.Column<DateTime>(type: "datetime(6)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Reviews", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Reviews_PortfolioImages_PortfolioImageId",
                        column: x => x.PortfolioImageId,
                        principalTable: "PortfolioImages",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_Reviews_appointments_AppointmentId",
                        column: x => x.AppointmentId,
                        principalTable: "appointments",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "design_revisions",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "char(36)", nullable: false),
                    DesignId = table.Column<Guid>(type: "char(36)", nullable: false),
                    VersionNumber = table.Column<int>(type: "int", nullable: false),
                    FileUrl = table.Column<string>(type: "varchar(1000)", maxLength: 1000, nullable: false),
                    Notes = table.Column<string>(type: "varchar(2000)", maxLength: 2000, nullable: true),
                    UploadedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    StudioId = table.Column<Guid>(type: "char(36)", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    DeletedAt = table.Column<DateTime>(type: "datetime(6)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_design_revisions", x => x.Id);
                    table.ForeignKey(
                        name: "fk_design_revisions_designs",
                        column: x => x.DesignId,
                        principalTable: "designs",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "launch_offer_step_ups",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "char(36)", nullable: false),
                    SubscriptionId = table.Column<Guid>(type: "char(36)", nullable: false),
                    StudioId = table.Column<Guid>(type: "char(36)", nullable: false),
                    State = table.Column<string>(type: "varchar(20)", maxLength: 20, nullable: false),
                    PokSubscriptionId = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: false),
                    OfferPokSubscriptionPlanId = table.Column<Guid>(type: "char(36)", nullable: false),
                    StandardPokSubscriptionPlanId = table.Column<Guid>(type: "char(36)", nullable: false),
                    StandardAmount = table.Column<decimal>(type: "decimal(10,2)", precision: 10, scale: 2, nullable: false),
                    Currency = table.Column<string>(type: "varchar(3)", maxLength: 3, nullable: false),
                    NoticeSentAt = table.Column<DateTime>(type: "datetime(6)", nullable: true),
                    NotBefore = table.Column<DateTime>(type: "datetime(6)", nullable: true),
                    DueAt = table.Column<DateTime>(type: "datetime(6)", nullable: true),
                    EndRequestedAt = table.Column<DateTime>(type: "datetime(6)", nullable: true),
                    Outcome = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    ClosedAt = table.Column<DateTime>(type: "datetime(6)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_launch_offer_step_ups", x => x.Id);
                    table.ForeignKey(
                        name: "fk_launch_offer_step_ups_subscriptions",
                        column: x => x.SubscriptionId,
                        principalTable: "subscriptions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "pok_period_end_charges",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "char(36)", nullable: false),
                    SubscriptionId = table.Column<Guid>(type: "char(36)", nullable: false),
                    StudioId = table.Column<Guid>(type: "char(36)", nullable: false),
                    Kind = table.Column<string>(type: "varchar(20)", maxLength: 20, nullable: false),
                    Status = table.Column<string>(type: "varchar(20)", maxLength: 20, nullable: false),
                    PokMerchantId = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: false),
                    SourcePokSubscriptionId = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: false),
                    PokSubscriptionPlanId = table.Column<Guid>(type: "char(36)", nullable: false),
                    Amount = table.Column<decimal>(type: "decimal(10,2)", precision: 10, scale: 2, nullable: false),
                    Currency = table.Column<string>(type: "varchar(3)", maxLength: 3, nullable: false),
                    DueAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    NewPokSubscriptionId = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: true),
                    ChargeAttemptedAt = table.Column<DateTime>(type: "datetime(6)", nullable: true),
                    ClosedAt = table.Column<DateTime>(type: "datetime(6)", nullable: true),
                    PlanKeptAt = table.Column<DateTime>(type: "datetime(6)", nullable: true),
                    FailedAt = table.Column<DateTime>(type: "datetime(6)", nullable: true),
                    RetryCount = table.Column<int>(type: "int", nullable: false),
                    NextRetryAt = table.Column<DateTime>(type: "datetime(6)", nullable: true),
                    Outcome = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: true),
                    RequestedByUserId = table.Column<Guid>(type: "char(36)", nullable: true),
                    StoppedByUserId = table.Column<Guid>(type: "char(36)", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_pok_period_end_charges", x => x.Id);
                    table.ForeignKey(
                        name: "fk_pok_period_end_charges_subscriptions",
                        column: x => x.SubscriptionId,
                        principalTable: "subscriptions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "pok_upgrades",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "char(36)", nullable: false),
                    SubscriptionId = table.Column<Guid>(type: "char(36)", nullable: false),
                    StudioId = table.Column<Guid>(type: "char(36)", nullable: false),
                    Status = table.Column<string>(type: "varchar(20)", maxLength: 20, nullable: false),
                    PokMerchantId = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: false),
                    PokSubscriptionId = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: false),
                    PokSubscriptionPlanId = table.Column<Guid>(type: "char(36)", nullable: false),
                    ReplacedPokMerchantId = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: false),
                    ReplacedPokSubscriptionId = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: false),
                    ReplacedCancelledAt = table.Column<DateTime>(type: "datetime(6)", nullable: true),
                    RefundChargeId = table.Column<Guid>(type: "char(36)", nullable: false),
                    RefundAmount = table.Column<decimal>(type: "decimal(10,2)", precision: 10, scale: 2, nullable: false),
                    RefundCurrency = table.Column<string>(type: "varchar(3)", maxLength: 3, nullable: false),
                    RefundRule = table.Column<string>(type: "varchar(20)", maxLength: 20, nullable: false),
                    MonthsUsed = table.Column<int>(type: "int", nullable: false),
                    MonthlyReferencePrice = table.Column<decimal>(type: "decimal(10,2)", precision: 10, scale: 2, nullable: false),
                    RequestedByUserId = table.Column<Guid>(type: "char(36)", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    CompletedAt = table.Column<DateTime>(type: "datetime(6)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_pok_upgrades", x => x.Id);
                    table.ForeignKey(
                        name: "fk_pok_upgrades_subscriptions",
                        column: x => x.SubscriptionId,
                        principalTable: "subscriptions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "subscription_invoice_payments",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "char(36)", nullable: false),
                    SubscriptionId = table.Column<Guid>(type: "char(36)", nullable: false),
                    StudioId = table.Column<Guid>(type: "char(36)", nullable: false),
                    PokChargeId = table.Column<string>(type: "varchar(80)", maxLength: 80, nullable: true),
                    AmountPaid = table.Column<decimal>(type: "decimal(10,2)", nullable: false),
                    DiscountAmount = table.Column<decimal>(type: "decimal(10,2)", nullable: false),
                    Currency = table.Column<string>(type: "varchar(3)", maxLength: 3, nullable: false),
                    PaidAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    PeriodStart = table.Column<DateTime>(type: "datetime(6)", nullable: true),
                    MonthlyReferencePrice = table.Column<decimal>(type: "decimal(10,2)", precision: 10, scale: 2, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_subscription_invoice_payments", x => x.Id);
                    table.ForeignKey(
                        name: "fk_subscription_invoice_payments_subscriptions",
                        column: x => x.SubscriptionId,
                        principalTable: "subscriptions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "subscription_refunds",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "char(36)", nullable: false),
                    SubscriptionId = table.Column<Guid>(type: "char(36)", nullable: false),
                    StudioId = table.Column<Guid>(type: "char(36)", nullable: false),
                    SubscriptionInvoicePaymentId = table.Column<Guid>(type: "char(36)", nullable: false),
                    Method = table.Column<string>(type: "varchar(20)", maxLength: 20, nullable: false),
                    PaidAt = table.Column<DateTime>(type: "datetime(6)", nullable: true),
                    PaidByUserId = table.Column<Guid>(type: "char(36)", nullable: true),
                    TransferReference = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: true),
                    Amount = table.Column<decimal>(type: "decimal(10,2)", precision: 10, scale: 2, nullable: false),
                    Currency = table.Column<string>(type: "varchar(3)", maxLength: 3, nullable: false),
                    MonthsUsed = table.Column<int>(type: "int", nullable: false),
                    AmountPaid = table.Column<decimal>(type: "decimal(10,2)", precision: 10, scale: 2, nullable: false),
                    MonthlyReferencePrice = table.Column<decimal>(type: "decimal(10,2)", precision: 10, scale: 2, nullable: false),
                    Rule = table.Column<string>(type: "varchar(20)", maxLength: 20, nullable: false),
                    InitiatedByUserId = table.Column<Guid>(type: "char(36)", nullable: false),
                    AdminReason = table.Column<string>(type: "varchar(2000)", maxLength: 2000, nullable: true),
                    Status = table.Column<string>(type: "varchar(20)", maxLength: 20, nullable: false),
                    FailureReason = table.Column<string>(type: "varchar(2000)", maxLength: 2000, nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_subscription_refunds", x => x.Id);
                    table.ForeignKey(
                        name: "fk_subscription_refunds_subscriptions",
                        column: x => x.SubscriptionId,
                        principalTable: "subscriptions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "subscription_revenue_events",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "char(36)", nullable: false),
                    SubscriptionId = table.Column<Guid>(type: "char(36)", nullable: false),
                    StudioId = table.Column<Guid>(type: "char(36)", nullable: false),
                    OccurredAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    Type = table.Column<string>(type: "varchar(20)", maxLength: 20, nullable: false),
                    PlanId = table.Column<Guid>(type: "char(36)", nullable: true),
                    Interval = table.Column<string>(type: "varchar(32)", maxLength: 32, nullable: true),
                    MrrBefore = table.Column<decimal>(type: "decimal(10,2)", precision: 10, scale: 2, nullable: false),
                    MrrAfter = table.Column<decimal>(type: "decimal(10,2)", precision: 10, scale: 2, nullable: false),
                    Currency = table.Column<string>(type: "varchar(3)", maxLength: 3, nullable: false, defaultValue: "eur"),
                    PreviousCurrency = table.Column<string>(type: "varchar(3)", maxLength: 3, nullable: true),
                    Source = table.Column<string>(type: "varchar(100)", maxLength: 100, nullable: false),
                    StripeEventId = table.Column<string>(type: "varchar(255)", maxLength: 255, nullable: true),
                    IdempotencyKey = table.Column<string>(type: "varchar(128)", maxLength: 128, nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_subscription_revenue_events", x => x.Id);
                    table.ForeignKey(
                        name: "fk_subscription_revenue_events_subscriptions",
                        column: x => x.SubscriptionId,
                        principalTable: "subscriptions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "session_splits",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "char(36)", nullable: false),
                    PaymentId = table.Column<Guid>(type: "char(36)", nullable: false),
                    Label = table.Column<string>(type: "varchar(100)", maxLength: 100, nullable: false),
                    Amount = table.Column<decimal>(type: "decimal(18,4)", nullable: false),
                    PaidAt = table.Column<DateTime>(type: "datetime(6)", nullable: true),
                    StudioId = table.Column<Guid>(type: "char(36)", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    DeletedAt = table.Column<DateTime>(type: "datetime(6)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_session_splits", x => x.Id);
                    table.ForeignKey(
                        name: "fk_session_splits_payments",
                        column: x => x.PaymentId,
                        principalTable: "payments",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "design_approvals",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "char(36)", nullable: false),
                    DesignRevisionId = table.Column<Guid>(type: "char(36)", nullable: false),
                    Status = table.Column<string>(type: "varchar(32)", maxLength: 32, nullable: false),
                    ClientNotes = table.Column<string>(type: "varchar(2000)", maxLength: 2000, nullable: true),
                    ReviewedAt = table.Column<DateTime>(type: "datetime(6)", nullable: true),
                    StudioId = table.Column<Guid>(type: "char(36)", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    DeletedAt = table.Column<DateTime>(type: "datetime(6)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_design_approvals", x => x.Id);
                    table.ForeignKey(
                        name: "fk_design_approvals_design_revisions",
                        column: x => x.DesignRevisionId,
                        principalTable: "design_revisions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "design_share_tokens",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "char(36)", nullable: false),
                    Token = table.Column<string>(type: "varchar(32)", maxLength: 32, nullable: false),
                    DesignRevisionId = table.Column<Guid>(type: "char(36)", nullable: false),
                    CreatedByUserId = table.Column<Guid>(type: "char(36)", nullable: false),
                    ExpiresAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    IsRevoked = table.Column<bool>(type: "tinyint(1)", nullable: false),
                    ViewCount = table.Column<int>(type: "int", nullable: false),
                    StudioId = table.Column<Guid>(type: "char(36)", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    DeletedAt = table.Column<DateTime>(type: "datetime(6)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_design_share_tokens", x => x.Id);
                    table.ForeignKey(
                        name: "FK_design_share_tokens_design_revisions_DesignRevisionId",
                        column: x => x.DesignRevisionId,
                        principalTable: "design_revisions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateIndex(
                name: "ix_appointment_attachments_appointment_id",
                table: "AppointmentAttachments",
                column: "AppointmentId");

            migrationBuilder.CreateIndex(
                name: "ix_AppointmentAttachments_studio_id",
                table: "AppointmentAttachments",
                column: "StudioId");

            migrationBuilder.CreateIndex(
                name: "ix_appointments_artist_date_enddate_status",
                table: "appointments",
                columns: new[] { "ArtistId", "Date", "EndDate", "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_appointments_ClientId",
                table: "appointments",
                column: "ClientId");

            migrationBuilder.CreateIndex(
                name: "IX_appointments_ServiceId",
                table: "appointments",
                column: "ServiceId");

            migrationBuilder.CreateIndex(
                name: "ix_appointments_studio_artist_date",
                table: "appointments",
                columns: new[] { "StudioId", "ArtistId", "Date" });

            migrationBuilder.CreateIndex(
                name: "ix_appointments_studio_id",
                table: "appointments",
                column: "StudioId");

            migrationBuilder.CreateIndex(
                name: "ix_artists_slug",
                table: "artists",
                column: "Slug");

            migrationBuilder.CreateIndex(
                name: "ix_artists_studio_email",
                table: "artists",
                columns: new[] { "StudioId", "Email" });

            migrationBuilder.CreateIndex(
                name: "ix_artists_studio_id",
                table: "artists",
                column: "StudioId");

            migrationBuilder.CreateIndex(
                name: "ix_artist_schedule_artist_id",
                table: "ArtistSchedules",
                column: "ArtistId");

            migrationBuilder.CreateIndex(
                name: "uix_artist_schedule_artist_day",
                table: "ArtistSchedules",
                columns: new[] { "ArtistId", "DayOfWeek" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_artist_time_off_artist_dates",
                table: "ArtistTimeOffs",
                columns: new[] { "ArtistId", "StartDate", "EndDate" });

            migrationBuilder.CreateIndex(
                name: "IX_AspNetRoleClaims_RoleId",
                table: "AspNetRoleClaims",
                column: "RoleId");

            migrationBuilder.CreateIndex(
                name: "RoleNameIndex",
                table: "AspNetRoles",
                column: "NormalizedName",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_AspNetUserClaims_UserId",
                table: "AspNetUserClaims",
                column: "UserId");

            migrationBuilder.CreateIndex(
                name: "IX_AspNetUserLogins_UserId",
                table: "AspNetUserLogins",
                column: "UserId");

            migrationBuilder.CreateIndex(
                name: "IX_AspNetUserRoles_RoleId",
                table: "AspNetUserRoles",
                column: "RoleId");

            migrationBuilder.CreateIndex(
                name: "EmailIndex",
                table: "AspNetUsers",
                column: "NormalizedEmail");

            migrationBuilder.CreateIndex(
                name: "UserNameIndex",
                table: "AspNetUsers",
                column: "NormalizedUserName",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_AuditLogEntries_Action",
                table: "AuditLogEntries",
                column: "Action");

            migrationBuilder.CreateIndex(
                name: "IX_AuditLogEntries_CreatedAt",
                table: "AuditLogEntries",
                column: "CreatedAt");

            migrationBuilder.CreateIndex(
                name: "IX_AuditLogEntries_StudioId",
                table: "AuditLogEntries",
                column: "StudioId");

            migrationBuilder.CreateIndex(
                name: "ix_backup_object_expiries_bucket_key_hash",
                table: "backup_object_expiries",
                columns: new[] { "Bucket", "KeyHash" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_booking_intakes_appointment_id",
                table: "booking_intakes",
                column: "AppointmentId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_booking_intakes_studio_id",
                table: "booking_intakes",
                column: "StudioId");

            migrationBuilder.CreateIndex(
                name: "ix_booking_draft_attachments_draft_id",
                table: "BookingDraftAttachments",
                column: "DraftId");

            migrationBuilder.CreateIndex(
                name: "ix_BookingDraftAttachments_studio_id",
                table: "BookingDraftAttachments",
                column: "StudioId");

            migrationBuilder.CreateIndex(
                name: "ix_booking_drafts_expires_at",
                table: "BookingDrafts",
                column: "ExpiresAt");

            migrationBuilder.CreateIndex(
                name: "ix_BookingDrafts_studio_id",
                table: "BookingDrafts",
                column: "StudioId");

            migrationBuilder.CreateIndex(
                name: "ux_booking_drafts_studio_user",
                table: "BookingDrafts",
                columns: new[] { "StudioId", "UserId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_booth_rent_charges_ArtistId",
                table: "booth_rent_charges",
                column: "ArtistId");

            migrationBuilder.CreateIndex(
                name: "IX_booth_rent_charges_BoothRentScheduleId",
                table: "booth_rent_charges",
                column: "BoothRentScheduleId");

            migrationBuilder.CreateIndex(
                name: "ix_booth_rent_charges_studio_id",
                table: "booth_rent_charges",
                column: "StudioId");

            migrationBuilder.CreateIndex(
                name: "IX_booth_rent_charges_StudioId_ArtistId",
                table: "booth_rent_charges",
                columns: new[] { "StudioId", "ArtistId" });

            migrationBuilder.CreateIndex(
                name: "IX_booth_rent_charges_StudioId_IsSettled",
                table: "booth_rent_charges",
                columns: new[] { "StudioId", "IsSettled" });

            migrationBuilder.CreateIndex(
                name: "IX_booth_rent_schedules_ArtistId",
                table: "booth_rent_schedules",
                column: "ArtistId");

            migrationBuilder.CreateIndex(
                name: "ix_booth_rent_schedules_studio_id",
                table: "booth_rent_schedules",
                column: "StudioId");

            migrationBuilder.CreateIndex(
                name: "IX_booth_rent_schedules_StudioId_ArtistId",
                table: "booth_rent_schedules",
                columns: new[] { "StudioId", "ArtistId" });

            migrationBuilder.CreateIndex(
                name: "ix_campaign_recipients_campaign_id_client_id",
                table: "campaign_recipients",
                columns: new[] { "CampaignId", "ClientId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_campaign_recipients_studio_id",
                table: "campaign_recipients",
                column: "StudioId");

            migrationBuilder.CreateIndex(
                name: "ix_campaigns_studio_id",
                table: "campaigns",
                column: "StudioId");

            migrationBuilder.CreateIndex(
                name: "ix_campaigns_studio_id_status",
                table: "campaigns",
                columns: new[] { "StudioId", "Status" });

            migrationBuilder.CreateIndex(
                name: "ix_chat_messages_conversation_created",
                table: "chat_messages",
                columns: new[] { "ConversationId", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "ix_chat_messages_conversation_sender_read",
                table: "chat_messages",
                columns: new[] { "ConversationId", "SenderUserId", "ReadAt" });

            migrationBuilder.CreateIndex(
                name: "ix_chat_messages_studio_id",
                table: "chat_messages",
                column: "StudioId");

            migrationBuilder.CreateIndex(
                name: "uix_client_notification_preferences_user_studio_type_channel",
                table: "client_notification_preferences",
                columns: new[] { "UserId", "StudioId", "Type", "Channel" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_client_profiles_allow_cross_tenant_read",
                table: "client_profiles",
                column: "AllowCrossTenantRead");

            migrationBuilder.CreateIndex(
                name: "ix_client_profiles_client_id",
                table: "client_profiles",
                column: "ClientId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_client_profiles_studio_id",
                table: "client_profiles",
                column: "StudioId");

            migrationBuilder.CreateIndex(
                name: "ix_client_referral_codes_studio_id",
                table: "client_referral_codes",
                column: "StudioId");

            migrationBuilder.CreateIndex(
                name: "ix_client_referral_codes_studio_id_code",
                table: "client_referral_codes",
                columns: new[] { "StudioId", "Code" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_client_referral_codes_studio_id_referrer_client_id",
                table: "client_referral_codes",
                columns: new[] { "StudioId", "ReferrerClientId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_client_referral_redemptions_code_id_redeemed_by_client_id",
                table: "client_referral_redemptions",
                columns: new[] { "ClientReferralCodeId", "RedeemedByClientId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_client_referral_redemptions_studio_id",
                table: "client_referral_redemptions",
                column: "StudioId");

            migrationBuilder.CreateIndex(
                name: "ix_client_referral_rewards_studio_id",
                table: "client_referral_rewards",
                column: "StudioId");

            migrationBuilder.CreateIndex(
                name: "ix_client_referral_rewards_studio_id_client_id",
                table: "client_referral_rewards",
                columns: new[] { "StudioId", "ClientId" });

            migrationBuilder.CreateIndex(
                name: "IX_clients_ArtistId",
                table: "clients",
                column: "ArtistId");

            migrationBuilder.CreateIndex(
                name: "ix_clients_studio_artist",
                table: "clients",
                columns: new[] { "StudioId", "ArtistId" });

            migrationBuilder.CreateIndex(
                name: "ix_clients_studio_email",
                table: "clients",
                columns: new[] { "StudioId", "Email" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_clients_studio_id",
                table: "clients",
                column: "StudioId");

            migrationBuilder.CreateIndex(
                name: "ix_clients_user_id",
                table: "clients",
                column: "UserId");

            migrationBuilder.CreateIndex(
                name: "IX_ConductReports_ArtistId",
                table: "ConductReports",
                column: "ArtistId");

            migrationBuilder.CreateIndex(
                name: "IX_ConductReports_Status",
                table: "ConductReports",
                column: "Status");

            migrationBuilder.CreateIndex(
                name: "IX_ConductReports_StudioId",
                table: "ConductReports",
                column: "StudioId");

            migrationBuilder.CreateIndex(
                name: "IX_consent_forms_AppointmentId",
                table: "consent_forms",
                column: "AppointmentId");

            migrationBuilder.CreateIndex(
                name: "IX_consent_forms_ClientId",
                table: "consent_forms",
                column: "ClientId");

            migrationBuilder.CreateIndex(
                name: "ix_consent_forms_studio_id",
                table: "consent_forms",
                column: "StudioId");

            migrationBuilder.CreateIndex(
                name: "IX_ConsentTemplates_StudioId_Kind_IsActive",
                table: "ConsentTemplates",
                columns: new[] { "StudioId", "Kind", "IsActive" });

            migrationBuilder.CreateIndex(
                name: "ix_conversations_studio_id",
                table: "conversations",
                column: "StudioId");

            migrationBuilder.CreateIndex(
                name: "ix_conversations_studio_participant_a_last_message",
                table: "conversations",
                columns: new[] { "StudioId", "ParticipantAUserId", "LastMessageAt" });

            migrationBuilder.CreateIndex(
                name: "ix_conversations_studio_participant_b_last_message",
                table: "conversations",
                columns: new[] { "StudioId", "ParticipantBUserId", "LastMessageAt" });

            migrationBuilder.CreateIndex(
                name: "ix_conversations_studio_participants",
                table: "conversations",
                columns: new[] { "StudioId", "ParticipantAUserId", "ParticipantBUserId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_deposit_rules_studio_id",
                table: "deposit_rules",
                column: "StudioId");

            migrationBuilder.CreateIndex(
                name: "ix_design_approvals_design_revision_id",
                table: "design_approvals",
                column: "DesignRevisionId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_design_approvals_studio_id",
                table: "design_approvals",
                column: "StudioId");

            migrationBuilder.CreateIndex(
                name: "ix_design_revisions_design_version",
                table: "design_revisions",
                columns: new[] { "DesignId", "VersionNumber" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_design_revisions_studio_id",
                table: "design_revisions",
                column: "StudioId");

            migrationBuilder.CreateIndex(
                name: "IX_design_share_tokens_DesignRevisionId",
                table: "design_share_tokens",
                column: "DesignRevisionId");

            migrationBuilder.CreateIndex(
                name: "ix_design_share_tokens_expires_at",
                table: "design_share_tokens",
                column: "ExpiresAt");

            migrationBuilder.CreateIndex(
                name: "ix_design_share_tokens_studio_id",
                table: "design_share_tokens",
                column: "StudioId");

            migrationBuilder.CreateIndex(
                name: "ix_design_share_tokens_token",
                table: "design_share_tokens",
                column: "Token",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_designs_ArtistId",
                table: "designs",
                column: "ArtistId");

            migrationBuilder.CreateIndex(
                name: "IX_designs_ClientId",
                table: "designs",
                column: "ClientId");

            migrationBuilder.CreateIndex(
                name: "ix_designs_studio_id",
                table: "designs",
                column: "StudioId");

            migrationBuilder.CreateIndex(
                name: "IX_designs_StudioId_IsCatalogItem",
                table: "designs",
                columns: new[] { "StudioId", "IsCatalogItem" });

            migrationBuilder.CreateIndex(
                name: "ix_exchange_rates_pair_date_source",
                table: "exchange_rates",
                columns: new[] { "BaseCurrency", "QuoteCurrency", "RateDate", "Source" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_FeedbackMessages_FeedbackReportId",
                table: "FeedbackMessages",
                column: "FeedbackReportId");

            migrationBuilder.CreateIndex(
                name: "IX_FeedbackReports_CreatedAt",
                table: "FeedbackReports",
                column: "CreatedAt");

            migrationBuilder.CreateIndex(
                name: "IX_FeedbackReports_Status",
                table: "FeedbackReports",
                column: "Status");

            migrationBuilder.CreateIndex(
                name: "IX_FeedbackReports_StudioId",
                table: "FeedbackReports",
                column: "StudioId");

            migrationBuilder.CreateIndex(
                name: "ix_gift_cards_studio_id",
                table: "gift_cards",
                column: "StudioId");

            migrationBuilder.CreateIndex(
                name: "ux_gift_cards_studio_code",
                table: "gift_cards",
                columns: new[] { "StudioId", "Code" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_help_search_logs_query_created_at",
                table: "help_search_logs",
                columns: new[] { "Query", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "ix_help_search_logs_studio_created_at",
                table: "help_search_logs",
                columns: new[] { "StudioId", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "ix_help_search_logs_studio_id",
                table: "help_search_logs",
                column: "StudioId");

            migrationBuilder.CreateIndex(
                name: "IX_ImpersonationSessions_ActorUserId",
                table: "ImpersonationSessions",
                column: "ActorUserId");

            migrationBuilder.CreateIndex(
                name: "IX_ImpersonationSessions_ExpiresAt",
                table: "ImpersonationSessions",
                column: "ExpiresAt");

            migrationBuilder.CreateIndex(
                name: "IX_InstagramConnections_ArtistId",
                table: "InstagramConnections",
                column: "ArtistId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_InstagramPosts_ArtistId_IsVisible",
                table: "InstagramPosts",
                columns: new[] { "ArtistId", "IsVisible" });

            migrationBuilder.CreateIndex(
                name: "IX_InstagramPosts_InstagramMediaId",
                table: "InstagramPosts",
                column: "InstagramMediaId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_intake_form_templates_studio_id",
                table: "intake_form_templates",
                column: "StudioId");

            migrationBuilder.CreateIndex(
                name: "IX_intake_forms_ClientId",
                table: "intake_forms",
                column: "ClientId");

            migrationBuilder.CreateIndex(
                name: "ix_intake_forms_studio_id",
                table: "intake_forms",
                column: "StudioId");

            migrationBuilder.CreateIndex(
                name: "ix_launch_offer_step_ups_state",
                table: "launch_offer_step_ups",
                column: "State");

            migrationBuilder.CreateIndex(
                name: "ix_launch_offer_step_ups_studio_id",
                table: "launch_offer_step_ups",
                column: "StudioId");

            migrationBuilder.CreateIndex(
                name: "ix_launch_offer_step_ups_subscription_id",
                table: "launch_offer_step_ups",
                column: "SubscriptionId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_manual_reminders_appointment_id",
                table: "manual_reminders",
                column: "AppointmentId");

            migrationBuilder.CreateIndex(
                name: "IX_manual_reminders_ArtistId",
                table: "manual_reminders",
                column: "ArtistId");

            migrationBuilder.CreateIndex(
                name: "ix_manual_reminders_client_id",
                table: "manual_reminders",
                column: "ClientId");

            migrationBuilder.CreateIndex(
                name: "ix_manual_reminders_studio_id",
                table: "manual_reminders",
                column: "StudioId");

            migrationBuilder.CreateIndex(
                name: "ix_manual_reminders_studio_scheduled_for",
                table: "manual_reminders",
                columns: new[] { "StudioId", "ScheduledFor" });

            migrationBuilder.CreateIndex(
                name: "ix_notification_logs_appointment_id",
                table: "notification_logs",
                column: "AppointmentId");

            migrationBuilder.CreateIndex(
                name: "ix_notification_logs_recipient_type",
                table: "notification_logs",
                column: "RecipientType");

            migrationBuilder.CreateIndex(
                name: "ix_notification_logs_sent_at",
                table: "notification_logs",
                column: "SentAt");

            migrationBuilder.CreateIndex(
                name: "ix_notification_logs_studio_created_at",
                table: "notification_logs",
                columns: new[] { "StudioId", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "ix_notification_logs_studio_id",
                table: "notification_logs",
                column: "StudioId");

            migrationBuilder.CreateIndex(
                name: "ix_notification_logs_studio_kind_sent_at",
                table: "notification_logs",
                columns: new[] { "StudioId", "Kind", "SentAt" });

            migrationBuilder.CreateIndex(
                name: "ix_notification_logs_studio_recipient",
                table: "notification_logs",
                columns: new[] { "StudioId", "RecipientId" });

            migrationBuilder.CreateIndex(
                name: "IX_NotificationSeenMarkers_UserId_StudioId",
                table: "NotificationSeenMarkers",
                columns: new[] { "UserId", "StudioId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_owner_monthly_reports_studio_id",
                table: "owner_monthly_reports",
                column: "StudioId");

            migrationBuilder.CreateIndex(
                name: "ix_owner_monthly_reports_studio_month",
                table: "owner_monthly_reports",
                columns: new[] { "StudioId", "Month" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_package_purchases_ClientId",
                table: "package_purchases",
                column: "ClientId");

            migrationBuilder.CreateIndex(
                name: "IX_package_purchases_ConfirmedAt",
                table: "package_purchases",
                column: "ConfirmedAt");

            migrationBuilder.CreateIndex(
                name: "IX_package_purchases_PackageId",
                table: "package_purchases",
                column: "PackageId");

            migrationBuilder.CreateIndex(
                name: "ix_package_purchases_studio_id",
                table: "package_purchases",
                column: "StudioId");

            migrationBuilder.CreateIndex(
                name: "IX_package_purchases_StudioId_ClientId",
                table: "package_purchases",
                columns: new[] { "StudioId", "ClientId" });

            migrationBuilder.CreateIndex(
                name: "ix_packages_studio_id",
                table: "packages",
                column: "StudioId");

            migrationBuilder.CreateIndex(
                name: "IX_payments_ClientId",
                table: "payments",
                column: "ClientId");

            migrationBuilder.CreateIndex(
                name: "ix_payments_studio_id",
                table: "payments",
                column: "StudioId");

            migrationBuilder.CreateIndex(
                name: "ux_payments_appointment_id",
                table: "payments",
                column: "AppointmentId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ux_plan_prices_plan_id_interval",
                table: "plan_prices",
                columns: new[] { "PlanId", "Interval" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_pok_period_end_charges_new_pok_subscription_id",
                table: "pok_period_end_charges",
                column: "NewPokSubscriptionId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_pok_period_end_charges_status_due_at",
                table: "pok_period_end_charges",
                columns: new[] { "Status", "DueAt" });

            migrationBuilder.CreateIndex(
                name: "ix_pok_period_end_charges_studio_id_status",
                table: "pok_period_end_charges",
                columns: new[] { "StudioId", "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_pok_period_end_charges_SubscriptionId",
                table: "pok_period_end_charges",
                column: "SubscriptionId");

            migrationBuilder.CreateIndex(
                name: "ix_pok_subscription_events_event_id",
                table: "pok_subscription_events",
                column: "EventId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_pok_subscription_events_processed_at",
                table: "pok_subscription_events",
                column: "ProcessedAt");

            migrationBuilder.CreateIndex(
                name: "ix_pok_subscription_events_subscription_created",
                table: "pok_subscription_events",
                columns: new[] { "PokSubscriptionId", "EventCreatedAt" });

            migrationBuilder.CreateIndex(
                name: "ix_pok_subscription_plans_lookup",
                table: "pok_subscription_plans",
                columns: new[] { "PlanId", "BillingInterval", "Currency", "IsFounding", "IsLaunchOffer", "IsActive" });

            migrationBuilder.CreateIndex(
                name: "ix_pok_subscription_plans_pok_plan_id",
                table: "pok_subscription_plans",
                column: "PokPlanId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_pok_upgrades_pok_subscription_id",
                table: "pok_upgrades",
                column: "PokSubscriptionId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_pok_upgrades_studio_id_status",
                table: "pok_upgrades",
                columns: new[] { "StudioId", "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_pok_upgrades_SubscriptionId",
                table: "pok_upgrades",
                column: "SubscriptionId");

            migrationBuilder.CreateIndex(
                name: "ix_portfolio_images_artist_id",
                table: "PortfolioImages",
                column: "ArtistId");

            migrationBuilder.CreateIndex(
                name: "ix_PortfolioImages_studio_id",
                table: "PortfolioImages",
                column: "StudioId");

            migrationBuilder.CreateIndex(
                name: "ix_promo_codes_studio_id",
                table: "promo_codes",
                column: "StudioId");

            migrationBuilder.CreateIndex(
                name: "IX_promo_codes_StudioId_Code",
                table: "promo_codes",
                columns: new[] { "StudioId", "Code" });

            migrationBuilder.CreateIndex(
                name: "ix_referral_codes_code",
                table: "referral_codes",
                column: "Code",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_referral_codes_studio_id",
                table: "referral_codes",
                column: "StudioId");

            migrationBuilder.CreateIndex(
                name: "ix_referral_redemptions_code_id",
                table: "referral_redemptions",
                column: "ReferralCodeId");

            migrationBuilder.CreateIndex(
                name: "ix_referral_redemptions_new_studio_id",
                table: "referral_redemptions",
                column: "NewStudioId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Reviews_AppointmentId",
                table: "Reviews",
                column: "AppointmentId");

            migrationBuilder.CreateIndex(
                name: "IX_Reviews_AppointmentId_ArtistId",
                table: "Reviews",
                columns: new[] { "AppointmentId", "ArtistId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Reviews_AppointmentId_StudioId",
                table: "Reviews",
                columns: new[] { "AppointmentId", "StudioId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Reviews_ArtistId",
                table: "Reviews",
                column: "ArtistId");

            migrationBuilder.CreateIndex(
                name: "IX_Reviews_AuthorUserId_PortfolioImageId",
                table: "Reviews",
                columns: new[] { "AuthorUserId", "PortfolioImageId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Reviews_PortfolioImageId",
                table: "Reviews",
                column: "PortfolioImageId");

            migrationBuilder.CreateIndex(
                name: "IX_Reviews_StudioId",
                table: "Reviews",
                column: "StudioId");

            migrationBuilder.CreateIndex(
                name: "IX_saved_payment_methods_ClientId",
                table: "saved_payment_methods",
                column: "ClientId");

            migrationBuilder.CreateIndex(
                name: "ix_saved_payment_methods_studio_id",
                table: "saved_payment_methods",
                column: "StudioId");

            migrationBuilder.CreateIndex(
                name: "ux_saved_payment_methods_studio_client_token",
                table: "saved_payment_methods",
                columns: new[] { "StudioId", "ClientId", "ProviderCardTokenId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_SavedPortfolioImages_PortfolioImageId",
                table: "SavedPortfolioImages",
                column: "PortfolioImageId");

            migrationBuilder.CreateIndex(
                name: "IX_SavedPortfolioImages_UserId_PortfolioImageId",
                table: "SavedPortfolioImages",
                columns: new[] { "UserId", "PortfolioImageId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_services_studio_id",
                table: "services",
                column: "StudioId");

            migrationBuilder.CreateIndex(
                name: "ix_services_studio_id_is_active",
                table: "services",
                columns: new[] { "StudioId", "IsActive" });

            migrationBuilder.CreateIndex(
                name: "IX_session_splits_PaymentId",
                table: "session_splits",
                column: "PaymentId");

            migrationBuilder.CreateIndex(
                name: "ix_session_splits_studio_id",
                table: "session_splits",
                column: "StudioId");

            migrationBuilder.CreateIndex(
                name: "ix_social_account_links_studio_id",
                table: "social_account_links",
                column: "StudioId");

            migrationBuilder.CreateIndex(
                name: "ix_social_account_links_subject_platform",
                table: "social_account_links",
                columns: new[] { "SubjectType", "SubjectId", "Platform" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_studio_api_keys_key_hash",
                table: "studio_api_keys",
                column: "KeyHash",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_studio_api_keys_studio_id",
                table: "studio_api_keys",
                column: "StudioId");

            migrationBuilder.CreateIndex(
                name: "ix_studio_join_invites_invited_email",
                table: "studio_join_invites",
                column: "InvitedEmail");

            migrationBuilder.CreateIndex(
                name: "ix_studio_join_invites_studio_id_invited_email",
                table: "studio_join_invites",
                columns: new[] { "StudioId", "InvitedEmail" });

            migrationBuilder.CreateIndex(
                name: "ix_studio_notification_preferences_studio_id",
                table: "studio_notification_preferences",
                column: "StudioId");

            migrationBuilder.CreateIndex(
                name: "uix_studio_notification_preferences_studio_type_channel",
                table: "studio_notification_preferences",
                columns: new[] { "StudioId", "Type", "Channel" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_studio_closures_studio_dates",
                table: "StudioClosures",
                columns: new[] { "StudioId", "StartDate", "EndDate" });

            migrationBuilder.CreateIndex(
                name: "IX_StudioCredentialRefs_StudioId_Provider",
                table: "StudioCredentialRefs",
                columns: new[] { "StudioId", "Provider" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_studio_hours_studio_id",
                table: "StudioHours",
                column: "StudioId");

            migrationBuilder.CreateIndex(
                name: "uix_studio_hours_studio_day",
                table: "StudioHours",
                columns: new[] { "StudioId", "DayOfWeek" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_studios_is_active",
                table: "studios",
                column: "IsActive");

            migrationBuilder.CreateIndex(
                name: "ix_studios_nipt",
                table: "studios",
                column: "Nipt");

            migrationBuilder.CreateIndex(
                name: "ix_studios_pending_referral_code_id",
                table: "studios",
                column: "PendingReferralCodeId");

            migrationBuilder.CreateIndex(
                name: "ix_studios_slug",
                table: "studios",
                column: "Slug",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_subscription_invoice_payments_paid_at",
                table: "subscription_invoice_payments",
                column: "PaidAt");

            migrationBuilder.CreateIndex(
                name: "ix_subscription_invoice_payments_pok_charge_id",
                table: "subscription_invoice_payments",
                column: "PokChargeId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_subscription_invoice_payments_studio_id",
                table: "subscription_invoice_payments",
                column: "StudioId");

            migrationBuilder.CreateIndex(
                name: "IX_subscription_invoice_payments_SubscriptionId",
                table: "subscription_invoice_payments",
                column: "SubscriptionId");

            migrationBuilder.CreateIndex(
                name: "ix_subscription_refunds_method_status",
                table: "subscription_refunds",
                columns: new[] { "Method", "Status" });

            migrationBuilder.CreateIndex(
                name: "ix_subscription_refunds_studio_id",
                table: "subscription_refunds",
                column: "StudioId");

            migrationBuilder.CreateIndex(
                name: "ix_subscription_refunds_subscription_invoice_payment_id",
                table: "subscription_refunds",
                column: "SubscriptionInvoicePaymentId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_subscription_refunds_SubscriptionId",
                table: "subscription_refunds",
                column: "SubscriptionId");

            migrationBuilder.CreateIndex(
                name: "ix_subscription_revenue_events_idempotency_key",
                table: "subscription_revenue_events",
                column: "IdempotencyKey",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_subscription_revenue_events_occurred_at",
                table: "subscription_revenue_events",
                column: "OccurredAt");

            migrationBuilder.CreateIndex(
                name: "ix_subscription_revenue_events_stripe_event_id",
                table: "subscription_revenue_events",
                column: "StripeEventId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_subscription_revenue_events_subscription_id",
                table: "subscription_revenue_events",
                column: "SubscriptionId");

            migrationBuilder.CreateIndex(
                name: "IX_subscriptions_PendingPlanId",
                table: "subscriptions",
                column: "PendingPlanId");

            migrationBuilder.CreateIndex(
                name: "IX_subscriptions_PlanId",
                table: "subscriptions",
                column: "PlanId");

            migrationBuilder.CreateIndex(
                name: "ix_subscriptions_pok_subscription_id",
                table: "subscriptions",
                column: "PokSubscriptionId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_subscriptions_PokSubscriptionPlanId",
                table: "subscriptions",
                column: "PokSubscriptionPlanId");

            migrationBuilder.CreateIndex(
                name: "ix_subscriptions_studio_id",
                table: "subscriptions",
                column: "StudioId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_tattoo_records_ArtistId",
                table: "tattoo_records",
                column: "ArtistId");

            migrationBuilder.CreateIndex(
                name: "IX_tattoo_records_ClientId",
                table: "tattoo_records",
                column: "ClientId");

            migrationBuilder.CreateIndex(
                name: "ix_tattoo_records_studio_id",
                table: "tattoo_records",
                column: "StudioId");

            migrationBuilder.CreateIndex(
                name: "ix_traffic_daily_aggregates_bucket",
                table: "traffic_daily_aggregates",
                columns: new[] { "Date", "StudioId", "Role", "CountryCode" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_traffic_events_created_at",
                table: "traffic_events",
                column: "CreatedAt");

            migrationBuilder.CreateIndex(
                name: "ix_traffic_events_studio_created_at",
                table: "traffic_events",
                columns: new[] { "StudioId", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "ix_user_sessions_expires_at",
                table: "user_sessions",
                column: "ExpiresAt");

            migrationBuilder.CreateIndex(
                name: "ix_user_sessions_token_hash",
                table: "user_sessions",
                column: "TokenHash",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_user_sessions_user_id",
                table: "user_sessions",
                column: "UserId");

            migrationBuilder.CreateIndex(
                name: "IX_UserOnboardingStates_UserId_Role",
                table: "UserOnboardingStates",
                columns: new[] { "UserId", "Role" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_waitlist_entries_ArtistId",
                table: "waitlist_entries",
                column: "ArtistId");

            migrationBuilder.CreateIndex(
                name: "IX_waitlist_entries_ClientId",
                table: "waitlist_entries",
                column: "ClientId");

            migrationBuilder.CreateIndex(
                name: "ix_waitlist_entries_studio_id",
                table: "waitlist_entries",
                column: "StudioId");

            migrationBuilder.CreateIndex(
                name: "IX_waitlist_entries_StudioId_ArtistId_Status",
                table: "waitlist_entries",
                columns: new[] { "StudioId", "ArtistId", "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_waitlist_entries_StudioId_Status",
                table: "waitlist_entries",
                columns: new[] { "StudioId", "Status" });

            migrationBuilder.CreateIndex(
                name: "ix_webhook_deliveries_endpoint_attempted_at",
                table: "webhook_deliveries",
                columns: new[] { "WebhookEndpointId", "AttemptedAt" });

            migrationBuilder.CreateIndex(
                name: "ix_webhook_deliveries_studio_id",
                table: "webhook_deliveries",
                column: "StudioId");

            migrationBuilder.CreateIndex(
                name: "ix_webhook_endpoints_studio_id",
                table: "webhook_endpoints",
                column: "StudioId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "AppointmentAttachments");

            migrationBuilder.DropTable(
                name: "ArtistSchedules");

            migrationBuilder.DropTable(
                name: "ArtistTimeOffs");

            migrationBuilder.DropTable(
                name: "AspNetRoleClaims");

            migrationBuilder.DropTable(
                name: "AspNetUserClaims");

            migrationBuilder.DropTable(
                name: "AspNetUserLogins");

            migrationBuilder.DropTable(
                name: "AspNetUserRoles");

            migrationBuilder.DropTable(
                name: "AspNetUserTokens");

            migrationBuilder.DropTable(
                name: "AuditLogEntries");

            migrationBuilder.DropTable(
                name: "backup_object_expiries");

            migrationBuilder.DropTable(
                name: "booking_intakes");

            migrationBuilder.DropTable(
                name: "BookingDraftAttachments");

            migrationBuilder.DropTable(
                name: "booth_rent_charges");

            migrationBuilder.DropTable(
                name: "campaign_recipients");

            migrationBuilder.DropTable(
                name: "chat_messages");

            migrationBuilder.DropTable(
                name: "client_notification_preferences");

            migrationBuilder.DropTable(
                name: "client_profiles");

            migrationBuilder.DropTable(
                name: "client_referral_codes");

            migrationBuilder.DropTable(
                name: "client_referral_redemptions");

            migrationBuilder.DropTable(
                name: "client_referral_rewards");

            migrationBuilder.DropTable(
                name: "ConductReports");

            migrationBuilder.DropTable(
                name: "consent_forms");

            migrationBuilder.DropTable(
                name: "ConsentTemplates");

            migrationBuilder.DropTable(
                name: "DataProtectionKeys");

            migrationBuilder.DropTable(
                name: "deposit_rules");

            migrationBuilder.DropTable(
                name: "design_approvals");

            migrationBuilder.DropTable(
                name: "design_share_tokens");

            migrationBuilder.DropTable(
                name: "exchange_rates");

            migrationBuilder.DropTable(
                name: "FeedbackMessages");

            migrationBuilder.DropTable(
                name: "gift_cards");

            migrationBuilder.DropTable(
                name: "help_search_logs");

            migrationBuilder.DropTable(
                name: "ImpersonationSessions");

            migrationBuilder.DropTable(
                name: "InstagramConnections");

            migrationBuilder.DropTable(
                name: "InstagramPosts");

            migrationBuilder.DropTable(
                name: "intake_form_templates");

            migrationBuilder.DropTable(
                name: "intake_forms");

            migrationBuilder.DropTable(
                name: "launch_offer_step_ups");

            migrationBuilder.DropTable(
                name: "manual_reminders");

            migrationBuilder.DropTable(
                name: "notification_logs");

            migrationBuilder.DropTable(
                name: "NotificationSeenMarkers");

            migrationBuilder.DropTable(
                name: "owner_monthly_reports");

            migrationBuilder.DropTable(
                name: "package_purchases");

            migrationBuilder.DropTable(
                name: "plan_prices");

            migrationBuilder.DropTable(
                name: "pok_period_end_charges");

            migrationBuilder.DropTable(
                name: "pok_subscription_events");

            migrationBuilder.DropTable(
                name: "pok_upgrades");

            migrationBuilder.DropTable(
                name: "promo_codes");

            migrationBuilder.DropTable(
                name: "referral_redemptions");

            migrationBuilder.DropTable(
                name: "Reviews");

            migrationBuilder.DropTable(
                name: "saved_payment_methods");

            migrationBuilder.DropTable(
                name: "SavedPortfolioImages");

            migrationBuilder.DropTable(
                name: "session_splits");

            migrationBuilder.DropTable(
                name: "social_account_links");

            migrationBuilder.DropTable(
                name: "studio_api_keys");

            migrationBuilder.DropTable(
                name: "studio_join_invites");

            migrationBuilder.DropTable(
                name: "studio_notification_preferences");

            migrationBuilder.DropTable(
                name: "StudioClosures");

            migrationBuilder.DropTable(
                name: "StudioCredentialRefs");

            migrationBuilder.DropTable(
                name: "StudioHours");

            migrationBuilder.DropTable(
                name: "subscription_invoice_payments");

            migrationBuilder.DropTable(
                name: "subscription_refunds");

            migrationBuilder.DropTable(
                name: "subscription_revenue_events");

            migrationBuilder.DropTable(
                name: "tattoo_records");

            migrationBuilder.DropTable(
                name: "traffic_daily_aggregates");

            migrationBuilder.DropTable(
                name: "traffic_events");

            migrationBuilder.DropTable(
                name: "user_sessions");

            migrationBuilder.DropTable(
                name: "UserOnboardingStates");

            migrationBuilder.DropTable(
                name: "waitlist_entries");

            migrationBuilder.DropTable(
                name: "webhook_deliveries");

            migrationBuilder.DropTable(
                name: "webhook_endpoints");

            migrationBuilder.DropTable(
                name: "AspNetRoles");

            migrationBuilder.DropTable(
                name: "AspNetUsers");

            migrationBuilder.DropTable(
                name: "BookingDrafts");

            migrationBuilder.DropTable(
                name: "booth_rent_schedules");

            migrationBuilder.DropTable(
                name: "campaigns");

            migrationBuilder.DropTable(
                name: "conversations");

            migrationBuilder.DropTable(
                name: "design_revisions");

            migrationBuilder.DropTable(
                name: "FeedbackReports");

            migrationBuilder.DropTable(
                name: "packages");

            migrationBuilder.DropTable(
                name: "referral_codes");

            migrationBuilder.DropTable(
                name: "PortfolioImages");

            migrationBuilder.DropTable(
                name: "payments");

            migrationBuilder.DropTable(
                name: "subscriptions");

            migrationBuilder.DropTable(
                name: "designs");

            migrationBuilder.DropTable(
                name: "appointments");

            migrationBuilder.DropTable(
                name: "pok_subscription_plans");

            migrationBuilder.DropTable(
                name: "studios");

            migrationBuilder.DropTable(
                name: "clients");

            migrationBuilder.DropTable(
                name: "services");

            migrationBuilder.DropTable(
                name: "plans");

            migrationBuilder.DropTable(
                name: "artists");
        }
    }
}
