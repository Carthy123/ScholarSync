using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.Authentication.Cookies;
using ScholarSync.Data;
using ScholarSync.Models;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddRazorPages(options =>
{
    options.Conventions.AuthorizeFolder("/");
    options.Conventions.AllowAnonymousToFolder("/Account");
    options.Conventions.AllowAnonymousToPage("/Error");
});

builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
    .AddCookie(options =>
    {
        options.LoginPath = "/Account/Login";
        options.AccessDeniedPath = "/Account/Login";
        options.ExpireTimeSpan = TimeSpan.FromMinutes(30);
        options.SlidingExpiration = true;
        options.Cookie.HttpOnly = true;
        options.Cookie.SameSite = SameSiteMode.Lax;
        options.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
    });
builder.Services.AddAuthorization();
builder.Services.AddScoped<ScholarSync.Security.EmailSender>();
builder.Services.AddScoped<ScholarSync.Security.AuditService>();
builder.Services.AddScoped<ScholarSync.Security.SchoolAccessService>();
builder.Services.AddScoped<ScholarSync.Security.AcademicYearService>();
builder.Services.AddHttpContextAccessor();
builder.Services.AddHttpClient();
builder.Services.AddScoped<ScholarSync.Security.TwilioMessagingSender>();

var databaseProvider = builder.Configuration["DatabaseProvider"] ?? "Sqlite";
var useSqlServer = string.Equals(databaseProvider, "SqlServer", StringComparison.OrdinalIgnoreCase);
var defaultConnection = builder.Configuration.GetConnectionString("DefaultConnection");
builder.Services.AddDbContext<SchoolDbContext>(options =>
{
    if (useSqlServer)
        options.UseSqlServer(defaultConnection);
    else
        options.UseSqlite(defaultConnection);
});

var app = builder.Build();

// Apply any pending EF Core migrations when the application starts.
// This keeps the local SQLite schema aligned with the current data model.
using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<SchoolDbContext>();
    if (useSqlServer)
    {
        // Production databases are created from the current EF model. Keep the
        // SQLite compatibility repairs below isolated to the local provider.
        db.Database.EnsureCreated();
        if (!db.SchoolSettings.Any())
            db.SchoolSettings.Add(new SchoolSettings());
        if (!db.SchoolSubjects.Any())
        {
            db.SchoolSubjects.AddRange(
                new SchoolSubject { Name = "English Language", Level = "All levels" },
                new SchoolSubject { Name = "Mathematics", Level = "All levels" },
                new SchoolSubject { Name = "Science", Level = "Primary / JHS" },
                new SchoolSubject { Name = "Social Studies", Level = "Primary / JHS" },
                new SchoolSubject { Name = "Our World Our People (OWOP)", Level = "KG / Primary" },
                new SchoolSubject { Name = "History", Level = "JHS" },
                new SchoolSubject { Name = "Religious and Moral Education", Level = "All levels" },
                new SchoolSubject { Name = "Ghanaian Language", Level = "Primary / JHS" },
                new SchoolSubject { Name = "Computing / ICT", Level = "Primary / JHS" },
                new SchoolSubject { Name = "Creative Arts", Level = "KG / Primary" },
                new SchoolSubject { Name = "Physical Education", Level = "All levels" },
                new SchoolSubject { Name = "French", Level = "Primary / JHS" },
                new SchoolSubject { Name = "Career Technology", Level = "JHS" },
                new SchoolSubject { Name = "Robotics", Level = "All levels" });
        }
        db.SaveChanges();
    }
    else
    {
    db.Database.Migrate();

    db.Database.ExecuteSqlRaw("""
        CREATE TABLE IF NOT EXISTS SchoolSubjects (
            Id INTEGER NOT NULL CONSTRAINT PK_SchoolSubjects PRIMARY KEY AUTOINCREMENT,
            Name TEXT NOT NULL,
            Level TEXT NOT NULL DEFAULT 'All levels',
            IsActive INTEGER NOT NULL DEFAULT 1
        );
        CREATE UNIQUE INDEX IF NOT EXISTS IX_SchoolSubjects_Name_Level ON SchoolSubjects (Name, Level);
        """);
    if (!db.SchoolSubjects.Any())
    {
        db.SchoolSubjects.AddRange(
            new SchoolSubject { Name = "English Language", Level = "All levels" },
            new SchoolSubject { Name = "Mathematics", Level = "All levels" },
            new SchoolSubject { Name = "Science", Level = "Primary / JHS" },
            new SchoolSubject { Name = "Social Studies", Level = "Primary / JHS" },
            new SchoolSubject { Name = "Our World Our People (OWOP)", Level = "KG / Primary" },
            new SchoolSubject { Name = "History", Level = "JHS" },
            new SchoolSubject { Name = "Religious and Moral Education", Level = "All levels" },
            new SchoolSubject { Name = "Ghanaian Language", Level = "Primary / JHS" },
            new SchoolSubject { Name = "Computing / ICT", Level = "Primary / JHS" },
            new SchoolSubject { Name = "Creative Arts", Level = "KG / Primary" },
            new SchoolSubject { Name = "Physical Education", Level = "All levels" },
            new SchoolSubject { Name = "French", Level = "Primary / JHS" },
            new SchoolSubject { Name = "Career Technology", Level = "JHS" },
            new SchoolSubject { Name = "Robotics", Level = "All levels" });
        db.SaveChanges();
    }

    db.Database.ExecuteSqlRaw("""
        CREATE TABLE IF NOT EXISTS ClassSubjectAssignments (
            Id INTEGER NOT NULL CONSTRAINT PK_ClassSubjectAssignments PRIMARY KEY AUTOINCREMENT,
            SchoolClassId INTEGER NOT NULL,
            SchoolSubjectId INTEGER NOT NULL,
            CONSTRAINT FK_ClassSubjectAssignments_Classes_SchoolClassId FOREIGN KEY (SchoolClassId) REFERENCES Classes (Id) ON DELETE CASCADE,
            CONSTRAINT FK_ClassSubjectAssignments_Subjects_SchoolSubjectId FOREIGN KEY (SchoolSubjectId) REFERENCES SchoolSubjects (Id) ON DELETE CASCADE
        );
        CREATE UNIQUE INDEX IF NOT EXISTS IX_ClassSubjectAssignments_Class_Subject ON ClassSubjectAssignments (SchoolClassId, SchoolSubjectId);
        """);

    var activeSubjects = db.SchoolSubjects.Where(subject => subject.IsActive).ToList();
    var classes = db.Classes.ToList();
    foreach (var schoolClass in classes)
    {
        if (db.ClassSubjectAssignments.Any(assignment => assignment.SchoolClassId == schoolClass.Id))
            continue;

        var defaults = activeSubjects
            .Where(subject => subject.Level == "All levels" || IsSubjectLevelApplicable(subject.Level, schoolClass.Name))
            .Select(subject => new ClassSubjectAssignment { SchoolClassId = schoolClass.Id, SchoolSubjectId = subject.Id });
        db.ClassSubjectAssignments.AddRange(defaults);
    }
    db.SaveChanges();

    db.Database.ExecuteSqlRaw("""
        CREATE TABLE IF NOT EXISTS AttendanceRecords (
            Id INTEGER NOT NULL CONSTRAINT PK_AttendanceRecords PRIMARY KEY AUTOINCREMENT,
            StudentId INTEGER NOT NULL,
            AttendanceDate TEXT NOT NULL,
            Status TEXT NOT NULL,
            CONSTRAINT FK_AttendanceRecords_Students_StudentId
                FOREIGN KEY (StudentId) REFERENCES Students (Id) ON DELETE CASCADE
        );
        CREATE UNIQUE INDEX IF NOT EXISTS IX_AttendanceRecords_StudentId_AttendanceDate
            ON AttendanceRecords (StudentId, AttendanceDate);

        CREATE TABLE IF NOT EXISTS GradeRecords (
            Id INTEGER NOT NULL CONSTRAINT PK_GradeRecords PRIMARY KEY AUTOINCREMENT,
            StudentId INTEGER NOT NULL,
            Subject TEXT NOT NULL,
            Term TEXT NOT NULL DEFAULT 'First Term',
            AcademicYear TEXT NOT NULL DEFAULT '2026',
            Score TEXT NOT NULL,
            RecordedAt TEXT NOT NULL,
            CONSTRAINT FK_GradeRecords_Students_StudentId
                FOREIGN KEY (StudentId) REFERENCES Students (Id) ON DELETE CASCADE
        );

        CREATE TABLE IF NOT EXISTS AdminUsers (
            Id INTEGER NOT NULL CONSTRAINT PK_AdminUsers PRIMARY KEY AUTOINCREMENT,
            Username TEXT NOT NULL,
            Email TEXT NOT NULL DEFAULT '',
            Role TEXT NOT NULL DEFAULT 'Admin',
            PasswordHash TEXT NOT NULL,
            PasswordSalt TEXT NOT NULL,
            CreatedAt TEXT NOT NULL,
            FailedLoginAttempts INTEGER NOT NULL DEFAULT 0,
            LockoutEnd TEXT NULL
        );
        CREATE UNIQUE INDEX IF NOT EXISTS IX_AdminUsers_Username ON AdminUsers (Username);

        CREATE TABLE IF NOT EXISTS PasswordResetTokens (
            Id INTEGER NOT NULL CONSTRAINT PK_PasswordResetTokens PRIMARY KEY AUTOINCREMENT,
            AdminUserId INTEGER NOT NULL,
            TokenHash TEXT NOT NULL,
            ExpiresAt TEXT NOT NULL,
            UsedAt TEXT NULL,
            CONSTRAINT FK_PasswordResetTokens_AdminUsers_AdminUserId
                FOREIGN KEY (AdminUserId) REFERENCES AdminUsers (Id) ON DELETE CASCADE
        );
        CREATE INDEX IF NOT EXISTS IX_PasswordResetTokens_TokenHash ON PasswordResetTokens (TokenHash);

        CREATE TABLE IF NOT EXISTS AuditLogs (
            Id INTEGER NOT NULL CONSTRAINT PK_AuditLogs PRIMARY KEY AUTOINCREMENT,
            Username TEXT NOT NULL,
            Action TEXT NOT NULL,
            EntityType TEXT NOT NULL,
            EntityId INTEGER NULL,
            Details TEXT NOT NULL,
            CreatedAt TEXT NOT NULL
        );
        CREATE INDEX IF NOT EXISTS IX_AuditLogs_CreatedAt ON AuditLogs (CreatedAt);

        CREATE TABLE IF NOT EXISTS StudentEnrollments (
            Id INTEGER NOT NULL CONSTRAINT PK_StudentEnrollments PRIMARY KEY AUTOINCREMENT,
            StudentId INTEGER NOT NULL,
            SchoolClassId INTEGER NOT NULL,
            AcademicYear TEXT NOT NULL,
            CreatedAt TEXT NOT NULL,
            CONSTRAINT FK_StudentEnrollments_Students_StudentId FOREIGN KEY (StudentId) REFERENCES Students (Id) ON DELETE CASCADE,
            CONSTRAINT FK_StudentEnrollments_Classes_SchoolClassId FOREIGN KEY (SchoolClassId) REFERENCES Classes (Id) ON DELETE CASCADE
        );
        CREATE UNIQUE INDEX IF NOT EXISTS IX_StudentEnrollments_StudentId_AcademicYear ON StudentEnrollments (StudentId, AcademicYear);

        CREATE TABLE IF NOT EXISTS ClassTeachers (
            Id INTEGER NOT NULL CONSTRAINT PK_ClassTeachers PRIMARY KEY AUTOINCREMENT,
            SchoolClassId INTEGER NOT NULL,
            AdminUserId INTEGER NOT NULL,
            AssignedAt TEXT NOT NULL,
            CONSTRAINT FK_ClassTeachers_Classes_SchoolClassId FOREIGN KEY (SchoolClassId) REFERENCES Classes (Id) ON DELETE CASCADE,
            CONSTRAINT FK_ClassTeachers_AdminUsers_AdminUserId FOREIGN KEY (AdminUserId) REFERENCES AdminUsers (Id) ON DELETE CASCADE
        );
        CREATE UNIQUE INDEX IF NOT EXISTS IX_ClassTeachers_SchoolClassId ON ClassTeachers (SchoolClassId);

        CREATE TABLE IF NOT EXISTS FeePayments (
            Id INTEGER NOT NULL CONSTRAINT PK_FeePayments PRIMARY KEY AUTOINCREMENT,
            StudentId INTEGER NOT NULL,
            Term TEXT NOT NULL,
            AcademicYear TEXT NOT NULL,
            Amount TEXT NOT NULL,
            ReceiptNumber TEXT NULL,
            PaymentDate TEXT NOT NULL,
            Notes TEXT NULL,
            CONSTRAINT FK_FeePayments_Students_StudentId FOREIGN KEY (StudentId) REFERENCES Students (Id) ON DELETE CASCADE
        );
        CREATE INDEX IF NOT EXISTS IX_FeePayments_PaymentDate ON FeePayments (PaymentDate);

        CREATE TABLE IF NOT EXISTS FeeStructures (
            Id INTEGER NOT NULL CONSTRAINT PK_FeeStructures PRIMARY KEY AUTOINCREMENT,
            SchoolClassId INTEGER NOT NULL,
            Term TEXT NOT NULL,
            AcademicYear TEXT NOT NULL,
            Amount TEXT NOT NULL,
            Description TEXT NULL,
            CONSTRAINT FK_FeeStructures_Classes_SchoolClassId FOREIGN KEY (SchoolClassId) REFERENCES Classes (Id) ON DELETE CASCADE
        );

        CREATE TABLE IF NOT EXISTS SchoolEvents (
            Id INTEGER NOT NULL CONSTRAINT PK_SchoolEvents PRIMARY KEY AUTOINCREMENT,
            Title TEXT NOT NULL,
            EventType TEXT NOT NULL,
            StartDate TEXT NOT NULL,
            EndDate TEXT NOT NULL,
            Description TEXT NULL,
            Location TEXT NULL,
            CreatedAt TEXT NOT NULL,
            CreatedBy TEXT NULL
        );
        CREATE INDEX IF NOT EXISTS IX_SchoolEvents_StartDate ON SchoolEvents (StartDate);

        CREATE TABLE IF NOT EXISTS SchoolAnnouncements (
            Id INTEGER NOT NULL CONSTRAINT PK_SchoolAnnouncements PRIMARY KEY AUTOINCREMENT,
            Title TEXT NOT NULL,
            Message TEXT NOT NULL,
            Category TEXT NOT NULL,
            Priority TEXT NOT NULL,
            Audience TEXT NOT NULL,
            IsPinned INTEGER NOT NULL DEFAULT 0,
            CreatedAt TEXT NOT NULL,
            ExpiresAt TEXT NULL,
            CreatedBy TEXT NULL
        );
        CREATE INDEX IF NOT EXISTS IX_SchoolAnnouncements_ExpiresAt ON SchoolAnnouncements (ExpiresAt);

        CREATE TABLE IF NOT EXISTS AnnouncementAcknowledgements (
            Id INTEGER NOT NULL CONSTRAINT PK_AnnouncementAcknowledgements PRIMARY KEY AUTOINCREMENT,
            AnnouncementId INTEGER NOT NULL,
            Username TEXT NOT NULL,
            AcknowledgedAt TEXT NOT NULL,
            CONSTRAINT FK_AnnouncementAcknowledgements_SchoolAnnouncements_AnnouncementId FOREIGN KEY (AnnouncementId) REFERENCES SchoolAnnouncements (Id) ON DELETE CASCADE
        );
        CREATE UNIQUE INDEX IF NOT EXISTS IX_AnnouncementAcknowledgements_Announcement_Username ON AnnouncementAcknowledgements (AnnouncementId, Username);
        CREATE TABLE IF NOT EXISTS GuardianCommunications (
            Id INTEGER NOT NULL CONSTRAINT PK_GuardianCommunications PRIMARY KEY AUTOINCREMENT,
            StudentId INTEGER NOT NULL,
            RecipientName TEXT NOT NULL,
            RecipientEmail TEXT NULL,
            RecipientPhone TEXT NULL,
            Channel TEXT NOT NULL,
            Subject TEXT NOT NULL,
            Message TEXT NOT NULL,
            Status TEXT NOT NULL,
            StatusDetails TEXT NULL,
            ProviderMessageId TEXT NULL,
            CreatedAt TEXT NOT NULL,
            SentAt TEXT NULL,
            CreatedBy TEXT NULL,
            CONSTRAINT FK_GuardianCommunications_Students_StudentId FOREIGN KEY (StudentId) REFERENCES Students (Id) ON DELETE CASCADE
        );
        CREATE INDEX IF NOT EXISTS IX_GuardianCommunications_CreatedAt ON GuardianCommunications (CreatedAt);
        CREATE TABLE IF NOT EXISTS CommunicationTemplates (
            Id INTEGER NOT NULL CONSTRAINT PK_CommunicationTemplates PRIMARY KEY AUTOINCREMENT,
            Name TEXT NOT NULL,
            Category TEXT NOT NULL,
            Channel TEXT NOT NULL,
            Subject TEXT NOT NULL,
            Message TEXT NOT NULL,
            CreatedAt TEXT NOT NULL,
            CreatedBy TEXT NULL
        );
        CREATE UNIQUE INDEX IF NOT EXISTS IX_FeeStructures_Class_Term_Year ON FeeStructures (SchoolClassId, Term, AcademicYear);

        CREATE TABLE IF NOT EXISTS SchoolSettings (
            Id INTEGER NOT NULL CONSTRAINT PK_SchoolSettings PRIMARY KEY,
            SchoolName TEXT NOT NULL,
            AcademicYear TEXT NOT NULL,
            WelcomeMessage TEXT NOT NULL,
            SchoolAddress TEXT NOT NULL DEFAULT '',
            SchoolPhone TEXT NOT NULL DEFAULT '',
            SchoolEmail TEXT NOT NULL DEFAULT '',
            PrimaryColor TEXT NOT NULL,
            AccentColor TEXT NOT NULL,
            ShowAnnouncements INTEGER NOT NULL DEFAULT 1,
            ShowUpcomingActivities INTEGER NOT NULL DEFAULT 1,
            ShowNeedsAttention INTEGER NOT NULL DEFAULT 1,
            ShowTeacherWorkload INTEGER NOT NULL DEFAULT 1,
            ShowAnalytics INTEGER NOT NULL DEFAULT 1,
            ShowRecentStudents INTEGER NOT NULL DEFAULT 1,
            ShowQuickActions INTEGER NOT NULL DEFAULT 1,
            ShowRecentGrades INTEGER NOT NULL DEFAULT 1,
            ShowClassEnrollment INTEGER NOT NULL DEFAULT 1,
            ShowAttendanceOverview INTEGER NOT NULL DEFAULT 1,
            ShowStudentQuickAction INTEGER NOT NULL DEFAULT 1,
            ShowClassQuickAction INTEGER NOT NULL DEFAULT 1,
            ShowAttendanceQuickAction INTEGER NOT NULL DEFAULT 1,
            ShowGradesQuickAction INTEGER NOT NULL DEFAULT 1,
            ShowFeesQuickAction INTEGER NOT NULL DEFAULT 1,
            TeachersCanAccessFees INTEGER NOT NULL DEFAULT 1,
            TeachersCanAccessReports INTEGER NOT NULL DEFAULT 1,
            TeachersCanManageStudents INTEGER NOT NULL DEFAULT 1
        );
        INSERT INTO SchoolSettings (Id, SchoolName, AcademicYear, WelcomeMessage, PrimaryColor, AccentColor)
        SELECT 1, 'ScholarSync School', '2026', 'Welcome back. Here’s what’s happening today.', '#142B4A', '#40D6C2'
        WHERE NOT EXISTS (SELECT 1 FROM SchoolSettings WHERE Id = 1);
        """);

    var connection = db.Database.GetDbConnection();
    var closeConnection = connection.State != System.Data.ConnectionState.Open;
    if (closeConnection)
        connection.Open();
    var guardianCommunicationColumns = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    using (var command = connection.CreateCommand())
    {
        command.CommandText = "PRAGMA table_info(GuardianCommunications);";
        using var reader = command.ExecuteReader();
        while (reader.Read())
            guardianCommunicationColumns.Add(reader.GetString(1));
    }
    if (!guardianCommunicationColumns.Contains("ProviderMessageId"))
        db.Database.ExecuteSqlRaw("ALTER TABLE GuardianCommunications ADD COLUMN ProviderMessageId TEXT NULL;");
    var hasEmailColumn = false;
    using (var command = connection.CreateCommand())
    {
        command.CommandText = "PRAGMA table_info(AdminUsers);";
        using var reader = command.ExecuteReader();
        while (reader.Read())
            hasEmailColumn |= reader.GetString(1).Equals("Email", StringComparison.OrdinalIgnoreCase);
    }
    if (!hasEmailColumn)
        db.Database.ExecuteSqlRaw("ALTER TABLE AdminUsers ADD COLUMN Email TEXT NOT NULL DEFAULT '';");

    var hasRoleColumn = false;
    using (var command = connection.CreateCommand())
    {
        command.CommandText = "PRAGMA table_info(AdminUsers);";
        using var reader = command.ExecuteReader();
        while (reader.Read())
            hasRoleColumn |= reader.GetString(1).Equals("Role", StringComparison.OrdinalIgnoreCase);
    }
    if (!hasRoleColumn)
        db.Database.ExecuteSqlRaw("ALTER TABLE AdminUsers ADD COLUMN Role TEXT NOT NULL DEFAULT 'Admin';");

    var adminUserColumns = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    using (var command = connection.CreateCommand())
    {
        command.CommandText = "PRAGMA table_info(AdminUsers);";
        using var reader = command.ExecuteReader();
        while (reader.Read())
            adminUserColumns.Add(reader.GetString(1));
    }
    if (!adminUserColumns.Contains("FailedLoginAttempts"))
        db.Database.ExecuteSqlRaw("ALTER TABLE AdminUsers ADD COLUMN FailedLoginAttempts INTEGER NOT NULL DEFAULT 0;");
    if (!adminUserColumns.Contains("LockoutEnd"))
        db.Database.ExecuteSqlRaw("ALTER TABLE AdminUsers ADD COLUMN LockoutEnd TEXT NULL;");

    var hasLogoPathColumn = false;
    using (var command = connection.CreateCommand())
    {
        command.CommandText = "PRAGMA table_info(SchoolSettings);";
        using var reader = command.ExecuteReader();
        while (reader.Read())
            hasLogoPathColumn |= reader.GetString(1).Equals("LogoPath", StringComparison.OrdinalIgnoreCase);
    }
    if (!hasLogoPathColumn)
        db.Database.ExecuteSqlRaw("ALTER TABLE SchoolSettings ADD COLUMN LogoPath TEXT NOT NULL DEFAULT ''; ");

    var schoolSettingsColumns = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    using (var command = connection.CreateCommand())
    {
        command.CommandText = "PRAGMA table_info(SchoolSettings);";
        using var reader = command.ExecuteReader();
        while (reader.Read())
            schoolSettingsColumns.Add(reader.GetString(1));
    }
    if (!schoolSettingsColumns.Contains("SchoolAddress"))
        db.Database.ExecuteSqlRaw("ALTER TABLE SchoolSettings ADD COLUMN SchoolAddress TEXT NOT NULL DEFAULT ''; ");
    if (!schoolSettingsColumns.Contains("SchoolPhone"))
        db.Database.ExecuteSqlRaw("ALTER TABLE SchoolSettings ADD COLUMN SchoolPhone TEXT NOT NULL DEFAULT ''; ");
    if (!schoolSettingsColumns.Contains("SchoolEmail"))
        db.Database.ExecuteSqlRaw("ALTER TABLE SchoolSettings ADD COLUMN SchoolEmail TEXT NOT NULL DEFAULT ''; ");
    if (!schoolSettingsColumns.Contains("ShowAnnouncements")) db.Database.ExecuteSqlRaw("ALTER TABLE SchoolSettings ADD COLUMN ShowAnnouncements INTEGER NOT NULL DEFAULT 1;");
    if (!schoolSettingsColumns.Contains("ShowUpcomingActivities")) db.Database.ExecuteSqlRaw("ALTER TABLE SchoolSettings ADD COLUMN ShowUpcomingActivities INTEGER NOT NULL DEFAULT 1;");
    if (!schoolSettingsColumns.Contains("ShowNeedsAttention")) db.Database.ExecuteSqlRaw("ALTER TABLE SchoolSettings ADD COLUMN ShowNeedsAttention INTEGER NOT NULL DEFAULT 1;");
    if (!schoolSettingsColumns.Contains("ShowTeacherWorkload")) db.Database.ExecuteSqlRaw("ALTER TABLE SchoolSettings ADD COLUMN ShowTeacherWorkload INTEGER NOT NULL DEFAULT 1;");
    if (!schoolSettingsColumns.Contains("ShowAnalytics")) db.Database.ExecuteSqlRaw("ALTER TABLE SchoolSettings ADD COLUMN ShowAnalytics INTEGER NOT NULL DEFAULT 1;");
    if (!schoolSettingsColumns.Contains("ShowRecentStudents")) db.Database.ExecuteSqlRaw("ALTER TABLE SchoolSettings ADD COLUMN ShowRecentStudents INTEGER NOT NULL DEFAULT 1;");
    if (!schoolSettingsColumns.Contains("ShowQuickActions")) db.Database.ExecuteSqlRaw("ALTER TABLE SchoolSettings ADD COLUMN ShowQuickActions INTEGER NOT NULL DEFAULT 1;");
    if (!schoolSettingsColumns.Contains("ShowRecentGrades")) db.Database.ExecuteSqlRaw("ALTER TABLE SchoolSettings ADD COLUMN ShowRecentGrades INTEGER NOT NULL DEFAULT 1;");
    if (!schoolSettingsColumns.Contains("ShowClassEnrollment")) db.Database.ExecuteSqlRaw("ALTER TABLE SchoolSettings ADD COLUMN ShowClassEnrollment INTEGER NOT NULL DEFAULT 1;");
    if (!schoolSettingsColumns.Contains("ShowAttendanceOverview")) db.Database.ExecuteSqlRaw("ALTER TABLE SchoolSettings ADD COLUMN ShowAttendanceOverview INTEGER NOT NULL DEFAULT 1;");
    if (!schoolSettingsColumns.Contains("ShowStudentQuickAction")) db.Database.ExecuteSqlRaw("ALTER TABLE SchoolSettings ADD COLUMN ShowStudentQuickAction INTEGER NOT NULL DEFAULT 1;");
    if (!schoolSettingsColumns.Contains("ShowClassQuickAction")) db.Database.ExecuteSqlRaw("ALTER TABLE SchoolSettings ADD COLUMN ShowClassQuickAction INTEGER NOT NULL DEFAULT 1;");
    if (!schoolSettingsColumns.Contains("ShowAttendanceQuickAction")) db.Database.ExecuteSqlRaw("ALTER TABLE SchoolSettings ADD COLUMN ShowAttendanceQuickAction INTEGER NOT NULL DEFAULT 1;");
    if (!schoolSettingsColumns.Contains("ShowGradesQuickAction")) db.Database.ExecuteSqlRaw("ALTER TABLE SchoolSettings ADD COLUMN ShowGradesQuickAction INTEGER NOT NULL DEFAULT 1;");
    if (!schoolSettingsColumns.Contains("ShowFeesQuickAction")) db.Database.ExecuteSqlRaw("ALTER TABLE SchoolSettings ADD COLUMN ShowFeesQuickAction INTEGER NOT NULL DEFAULT 1;");
    if (!schoolSettingsColumns.Contains("TeachersCanAccessFees")) db.Database.ExecuteSqlRaw("ALTER TABLE SchoolSettings ADD COLUMN TeachersCanAccessFees INTEGER NOT NULL DEFAULT 1;");
    if (!schoolSettingsColumns.Contains("TeachersCanAccessReports")) db.Database.ExecuteSqlRaw("ALTER TABLE SchoolSettings ADD COLUMN TeachersCanAccessReports INTEGER NOT NULL DEFAULT 1;");
    if (!schoolSettingsColumns.Contains("TeachersCanManageStudents")) db.Database.ExecuteSqlRaw("ALTER TABLE SchoolSettings ADD COLUMN TeachersCanManageStudents INTEGER NOT NULL DEFAULT 1;");
    if (!schoolSettingsColumns.Contains("ShowHealthWelfare")) db.Database.ExecuteSqlRaw("ALTER TABLE SchoolSettings ADD COLUMN ShowHealthWelfare INTEGER NOT NULL DEFAULT 1;");
    if (!schoolSettingsColumns.Contains("GradeAThreshold")) db.Database.ExecuteSqlRaw("ALTER TABLE SchoolSettings ADD COLUMN GradeAThreshold TEXT NOT NULL DEFAULT '80';");
    if (!schoolSettingsColumns.Contains("GradeBThreshold")) db.Database.ExecuteSqlRaw("ALTER TABLE SchoolSettings ADD COLUMN GradeBThreshold TEXT NOT NULL DEFAULT '70';");
    if (!schoolSettingsColumns.Contains("GradeCThreshold")) db.Database.ExecuteSqlRaw("ALTER TABLE SchoolSettings ADD COLUMN GradeCThreshold TEXT NOT NULL DEFAULT '60';");
    if (!schoolSettingsColumns.Contains("GradeDThreshold")) db.Database.ExecuteSqlRaw("ALTER TABLE SchoolSettings ADD COLUMN GradeDThreshold TEXT NOT NULL DEFAULT '50';");

    var studentColumns = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    using (var command = connection.CreateCommand())
    {
        command.CommandText = "PRAGMA table_info(Students);";
        using var reader = command.ExecuteReader();
        while (reader.Read())
            studentColumns.Add(reader.GetString(1));
    }
    if (!studentColumns.Contains("GuardianEmail"))
        db.Database.ExecuteSqlRaw("ALTER TABLE Students ADD COLUMN GuardianEmail TEXT NULL;");
    if (!studentColumns.Contains("GuardianAddress"))
        db.Database.ExecuteSqlRaw("ALTER TABLE Students ADD COLUMN GuardianAddress TEXT NULL;");
    if (!studentColumns.Contains("GuardianPreferredChannel"))
        db.Database.ExecuteSqlRaw("ALTER TABLE Students ADD COLUMN GuardianPreferredChannel TEXT NOT NULL DEFAULT 'Any';");
    if (!studentColumns.Contains("GuardianCommunicationOptOut"))
        db.Database.ExecuteSqlRaw("ALTER TABLE Students ADD COLUMN GuardianCommunicationOptOut INTEGER NOT NULL DEFAULT 0;");
    if (!studentColumns.Contains("GuardianContactVerified"))
        db.Database.ExecuteSqlRaw("ALTER TABLE Students ADD COLUMN GuardianContactVerified INTEGER NOT NULL DEFAULT 0;");
    if (!studentColumns.Contains("EmergencyContactName"))
        db.Database.ExecuteSqlRaw("ALTER TABLE Students ADD COLUMN EmergencyContactName TEXT NULL;");
    if (!studentColumns.Contains("EmergencyContactPhone"))
        db.Database.ExecuteSqlRaw("ALTER TABLE Students ADD COLUMN EmergencyContactPhone TEXT NULL;");
    if (!studentColumns.Contains("IsArchived"))
        db.Database.ExecuteSqlRaw("ALTER TABLE Students ADD COLUMN IsArchived INTEGER NOT NULL DEFAULT 0;");
    if (!studentColumns.Contains("ArchivedAt"))
        db.Database.ExecuteSqlRaw("ALTER TABLE Students ADD COLUMN ArchivedAt TEXT NULL;");
    if (!studentColumns.Contains("ArchivedBy"))
        db.Database.ExecuteSqlRaw("ALTER TABLE Students ADD COLUMN ArchivedBy TEXT NULL;");
    if (!studentColumns.Contains("PhotoPath"))
        db.Database.ExecuteSqlRaw("ALTER TABLE Students ADD COLUMN PhotoPath TEXT NULL;");
    if (!studentColumns.Contains("MedicalConditions"))
        db.Database.ExecuteSqlRaw("ALTER TABLE Students ADD COLUMN MedicalConditions TEXT NULL;");
    if (!studentColumns.Contains("Allergies"))
        db.Database.ExecuteSqlRaw("ALTER TABLE Students ADD COLUMN Allergies TEXT NULL;");
    if (!studentColumns.Contains("BloodGroup"))
        db.Database.ExecuteSqlRaw("ALTER TABLE Students ADD COLUMN BloodGroup TEXT NULL;");
    if (!studentColumns.Contains("MedicationNotes"))
        db.Database.ExecuteSqlRaw("ALTER TABLE Students ADD COLUMN MedicationNotes TEXT NULL;");
    if (!studentColumns.Contains("DoctorName"))
        db.Database.ExecuteSqlRaw("ALTER TABLE Students ADD COLUMN DoctorName TEXT NULL;");
    if (!studentColumns.Contains("DoctorPhone"))
        db.Database.ExecuteSqlRaw("ALTER TABLE Students ADD COLUMN DoctorPhone TEXT NULL;");
    if (!studentColumns.Contains("WelfareNotes"))
        db.Database.ExecuteSqlRaw("ALTER TABLE Students ADD COLUMN WelfareNotes TEXT NULL;");
    var gradeColumns = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    using (var command = connection.CreateCommand())
    {
        command.CommandText = "PRAGMA table_info(GradeRecords);";
        using var reader = command.ExecuteReader();
        while (reader.Read())
            gradeColumns.Add(reader.GetString(1));
    }
    if (!gradeColumns.Contains("Term"))
        db.Database.ExecuteSqlRaw("ALTER TABLE GradeRecords ADD COLUMN Term TEXT NOT NULL DEFAULT 'First Term';");
    if (!gradeColumns.Contains("AcademicYear"))
        db.Database.ExecuteSqlRaw("ALTER TABLE GradeRecords ADD COLUMN AcademicYear TEXT NOT NULL DEFAULT '';");
    if (closeConnection)
        connection.Close();

    foreach (var grade in db.GradeRecords.Where(grade => string.IsNullOrWhiteSpace(grade.AcademicYear)).ToList())
        grade.AcademicYear = DateTime.UtcNow.Year.ToString();
    db.SaveChanges();

    var duplicateGradeGroups = db.GradeRecords
        .ToList()
        .GroupBy(grade => new
        {
            grade.StudentId,
            Subject = grade.Subject.Trim().ToUpperInvariant(),
            Term = grade.Term.Trim().ToUpperInvariant(),
            AcademicYear = grade.AcademicYear.Trim().ToUpperInvariant()
        })
        .Where(group => group.Count() > 1)
        .ToList();
    foreach (var duplicateGroup in duplicateGradeGroups)
        db.GradeRecords.RemoveRange(duplicateGroup.OrderByDescending(grade => grade.Id).Skip(1));
    db.SaveChanges();
    db.Database.ExecuteSqlRaw("CREATE UNIQUE INDEX IF NOT EXISTS IX_GradeRecords_Student_Subject_Term_Year ON GradeRecords (StudentId, Subject, Term, AcademicYear);");

    var duplicateReceiptGroups = db.FeePayments
        .Where(payment => payment.ReceiptNumber != null && payment.ReceiptNumber != "")
        .ToList()
        .GroupBy(payment => payment.ReceiptNumber!.Trim().ToUpperInvariant())
        .Where(group => group.Count() > 1)
        .ToList();
    foreach (var duplicateGroup in duplicateReceiptGroups)
        foreach (var duplicatePayment in duplicateGroup.OrderBy(payment => payment.Id).Skip(1))
            duplicatePayment.ReceiptNumber = null;
    db.SaveChanges();
    db.Database.ExecuteSqlRaw("CREATE UNIQUE INDEX IF NOT EXISTS IX_FeePayments_ReceiptNumber ON FeePayments (lower(ReceiptNumber)) WHERE ReceiptNumber IS NOT NULL AND trim(ReceiptNumber) <> '';");

    var academicYear = DateTime.UtcNow.Year.ToString();
    var defaultClassNames = new[]
    {
        "Creche",
        "KG 1",
        "KG 2",
        "Grade 1",
        "Grade 2",
        "Grade 3",
        "Grade 4",
        "Grade 5",
        "Grade 6",
        "Grade 7",
        "Grade 8",
        "Grade 9"
    };

    foreach (var className in defaultClassNames)
    {
        if (!db.Classes.Any(schoolClass =>
                schoolClass.Name == className && schoolClass.AcademicYear == academicYear))
        {
            db.Classes.Add(new SchoolClass
            {
                Name = className,
                AcademicYear = academicYear
            });
        }
    }

    db.SaveChanges();

    // Merge legacy Primary and JHS labels into Grade 1–9 while preserving linked records.
    var legacyClassMappings = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        ["Primary 1"] = "Grade 1",
        ["Primary 2"] = "Grade 2",
        ["Primary 3"] = "Grade 3",
        ["Primary 4"] = "Grade 4",
        ["Primary 5"] = "Grade 5",
        ["Primary 6"] = "Grade 6",
        ["JHS 1"] = "Grade 7",
        ["JHS 2"] = "Grade 8",
        ["JHS 3"] = "Grade 9"
    };
    foreach (var mapping in legacyClassMappings)
    {
        var legacyClasses = db.Classes
            .Where(schoolClass => schoolClass.Name.ToLower() == mapping.Key.ToLower())
            .ToList();
        foreach (var legacyClass in legacyClasses)
        {
            var targetClass = db.Classes.FirstOrDefault(schoolClass =>
                schoolClass.Id != legacyClass.Id &&
                schoolClass.Name == mapping.Value &&
                schoolClass.AcademicYear == legacyClass.AcademicYear);

            if (targetClass == null)
            {
                legacyClass.Name = mapping.Value;
                continue;
            }

            foreach (var student in db.Students.Where(student => student.SchoolClassId == legacyClass.Id).ToList())
                student.SchoolClassId = targetClass.Id;

            foreach (var enrollment in db.StudentEnrollments.Where(enrollment => enrollment.SchoolClassId == legacyClass.Id).ToList())
            {
                var targetEnrollmentExists = db.StudentEnrollments.Any(existing =>
                    existing.Id != enrollment.Id &&
                    existing.StudentId == enrollment.StudentId &&
                    existing.AcademicYear == enrollment.AcademicYear);
                if (targetEnrollmentExists)
                    db.StudentEnrollments.Remove(enrollment);
                else
                    enrollment.SchoolClassId = targetClass.Id;
            }

            foreach (var assignment in db.ClassTeachers.Where(assignment => assignment.SchoolClassId == legacyClass.Id).ToList())
            {
                if (db.ClassTeachers.Any(existing => existing.SchoolClassId == targetClass.Id))
                    db.ClassTeachers.Remove(assignment);
                else
                    assignment.SchoolClassId = targetClass.Id;
            }

            foreach (var structure in db.FeeStructures.Where(structure => structure.SchoolClassId == legacyClass.Id).ToList())
            {
                var targetStructureExists = db.FeeStructures.Any(existing =>
                    existing.Id != structure.Id &&
                    existing.SchoolClassId == targetClass.Id &&
                    existing.Term == structure.Term &&
                    existing.AcademicYear == structure.AcademicYear);
                if (targetStructureExists)
                    db.FeeStructures.Remove(structure);
                else
                    structure.SchoolClassId = targetClass.Id;
            }

            db.Classes.Remove(legacyClass);
        }
    }
    db.SaveChanges();

    // Repair duplicate class rows created before the unique class rule existed.
    var duplicateClassGroups = db.Classes
        .ToList()
        .GroupBy(schoolClass => new { schoolClass.Name, schoolClass.AcademicYear })
        .Where(group => group.Count() > 1)
        .ToList();
    foreach (var duplicateGroup in duplicateClassGroups)
    {
        var keep = duplicateGroup.OrderBy(schoolClass => schoolClass.Id).First();
        var duplicateIds = duplicateGroup.Where(schoolClass => schoolClass.Id != keep.Id).Select(schoolClass => schoolClass.Id).ToList();
        var affectedStudents = db.Students.Where(student => student.SchoolClassId.HasValue && duplicateIds.Contains(student.SchoolClassId.Value)).ToList();
        foreach (var student in affectedStudents)
            student.SchoolClassId = keep.Id;
        db.Classes.RemoveRange(duplicateGroup.Where(schoolClass => schoolClass.Id != keep.Id));
    }
    db.SaveChanges();
    db.Database.ExecuteSqlRaw("CREATE UNIQUE INDEX IF NOT EXISTS IX_Classes_Name_AcademicYear ON Classes (Name, AcademicYear);");
    }
}

static bool IsSubjectLevelApplicable(string level, string className)
{
    var name = className.ToLowerInvariant();
    var isKg = name.StartsWith("kg");
    var isPrimary = name.StartsWith("grade ") && int.TryParse(name[6..], out var grade) && grade is >= 1 and <= 6;
    var isJhs = name.StartsWith("jhs") || (name.StartsWith("grade ") && int.TryParse(name[6..], out var jhsGrade) && jhsGrade is >= 7 and <= 9);
    return level switch
    {
        "Creche" => name.Contains("creche"),
        "KG" => isKg,
        "Primary" => isPrimary,
        "JHS" => isJhs,
        "KG / Primary" => isKg || isPrimary,
        "Primary / JHS" => isPrimary || isJhs,
        _ => true
    };
}

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error");
    app.UseHsts();
}

app.UseStaticFiles();

app.UseRouting();

app.UseAuthentication();
app.UseAuthorization();

app.MapRazorPages();

app.Run();
