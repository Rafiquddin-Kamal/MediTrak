using MediTrack.Web.Data;
using MediTrack.Web.BackgroundServices;
using MediTrack.Web.Infrastructure;
using MediTrack.Web.Models;
using MediTrack.Web.Repositories;
using MediTrack.Web.Services;
using MediTrack.Web.Settings;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Identity;

var builder = WebApplication.CreateBuilder(args);

// ---------- Configuration ----------
builder.Services.Configure<MongoDbSettings>(builder.Configuration.GetSection("MongoDb"));

// ---------- Data layer (Model side) ----------
// MongoClient is thread-safe and meant to be reused, so the context is a singleton.
builder.Services.AddSingleton<MongoDbContext>();
builder.Services.AddScoped<IUserRepository, UserRepository>();
builder.Services.AddScoped<IEncounterRepository, EncounterRepository>();
builder.Services.AddScoped<IMedicalHistoryRepository, MedicalHistoryRepository>();
builder.Services.AddScoped<IHospitalRepository, HospitalRepository>();
builder.Services.AddScoped<IDepartmentRepository, DepartmentRepository>();
builder.Services.AddScoped<IPharmacyRepository, PharmacyRepository>();
builder.Services.AddScoped<IDoctorProfileRepository, DoctorProfileRepository>();
builder.Services.AddScoped<IPatientProfileRepository, PatientProfileRepository>();
builder.Services.AddScoped<INotificationRepository, NotificationRepository>();
builder.Services.AddScoped<IAvailabilityTemplateRepository, AvailabilityTemplateRepository>();
builder.Services.AddScoped<ISlotRepository, SlotRepository>();
builder.Services.AddScoped<IAppointmentRepository, AppointmentRepository>();
builder.Services.AddScoped<IQueueRepository, QueueRepository>();
builder.Services.AddScoped<IWaitlistRepository, WaitlistRepository>();
builder.Services.AddScoped<IReminderRepository, ReminderRepository>();   // F14
builder.Services.AddScoped<IFeedbackRepository, FeedbackRepository>();   // F13
builder.Services.AddScoped<ILabOrderRepository, LabOrderRepository>();   // F9
builder.Services.AddScoped<IReportFileStore, GridFsReportFileStore>();   // F9
builder.Services.AddScoped<IDoctorLeaveRepository, DoctorLeaveRepository>();
builder.Services.AddScoped<IMedicineRepository, MedicineRepository>();   // F15
builder.Services.AddScoped<IInventoryRepository, InventoryRepository>();   // F15
builder.Services.AddScoped<IPharmacistProfileRepository, PharmacistProfileRepository>();   // F15
builder.Services.AddScoped<IPrescriptionRepository, PrescriptionRepository>();   // F17
builder.Services.AddScoped<IDrugInteractionRepository, DrugInteractionRepository>();   // F18
builder.Services.AddScoped<IPharmacyOrderRepository, PharmacyOrderRepository>();   // F19

// ---------- Business logic ----------
builder.Services.AddSingleton<IPasswordHasher<User>, PasswordHasher<User>>();
builder.Services.AddScoped<IAuthService, AuthService>();
builder.Services.AddScoped<IAdminDoctorService, AdminDoctorService>();
builder.Services.AddScoped<IDoctorCredentialVerificationService, DoctorCredentialVerificationService>();
builder.Services.AddHostedService<DoctorLicenceExpiryWorker>();
builder.Services.AddScoped<IProfileService, ProfileService>();
builder.Services.AddScoped<INotificationService, NotificationService>();
builder.Services.AddScoped<IAvailabilityService, AvailabilityService>();
builder.Services.AddScoped<IAvailabilityManagementService, AvailabilityManagementService>();

// F2 – Online Appointment Booking
builder.Services.AddScoped<BookingRules>();   // F2 rules shared with F5
builder.Services.AddScoped<IAppointmentService, AppointmentService>();
builder.Services.AddScoped<IDoctorSearchService, DoctorSearchService>();   // F4: books through IAppointmentService
builder.Services.AddScoped<IScheduleChangeService, ScheduleChangeService>();
builder.Services.AddScoped<IDoctorLeaveService, DoctorLeaveService>();
builder.Services.AddHostedService<DoctorLeaveEscalationWorker>();
builder.Services.AddScoped<IQueueService, QueueService>();
builder.Services.AddScoped<IVisitStatusService, VisitStatusService>();
builder.Services.AddHostedService<NoShowWorker>();

// F5 – Waitlist & Auto Slot Allocation
builder.Services.AddScoped<IWaitlistService, WaitlistService>();
builder.Services.AddHostedService<WaitlistHoldWorker>();

// F13 – Patient Feedback & Ratings
builder.Services.AddScoped<IFeedbackService, FeedbackService>();

// F14 – Appointment Confirmation & Reminders
builder.Services.AddScoped<IReminderService, ReminderService>();
builder.Services.AddHostedService<ReminderWorker>();

// F9 – Lab Test Ordering & Result Review
builder.Services.AddScoped<ILabService, LabService>();

// F15 – Medicine Catalog & Pharmacy Inventory
builder.Services.AddScoped<IMedicineCatalogService, MedicineCatalogService>();
builder.Services.AddScoped<IInventoryService, InventoryService>();

// F17 – E-Prescription Management, F18 – Drug Interaction & Allergy Alerts
builder.Services.AddScoped<IPrescriptionSafetyService, PrescriptionSafetyService>();
builder.Services.AddScoped<IPrescriptionService, PrescriptionService>();
builder.Services.AddSingleton<IPrescriptionPdf, PrescriptionPdf>();

// F16 – Pharmacy Matching & Medicine Availability, F19 – Pharmacy Fulfilment & Order Tracking
builder.Services.AddScoped<IPharmacyMatchingService, PharmacyMatchingService>();
builder.Services.AddScoped<IPharmacyOrderService, PharmacyOrderService>();

// F20 – Analytics & Reporting Dashboard
builder.Services.AddScoped<IAnalyticsRepository, AnalyticsRepository>();
builder.Services.AddScoped<IAnalyticsService, AnalyticsService>();

// F8 – Patient Health Record & Medical History
builder.Services.AddSingleton(TimeProvider.System);   // injectable clock, so the 24-hour rule can be unit-tested
builder.Services.AddScoped<IRecordAccessPolicy, ConsentRecordAccessPolicy>();   // F12: consent and access log; one decision per request
builder.Services.AddScoped<IRecordAccessRepository, RecordAccessRepository>();
builder.Services.AddScoped<IRecordAccessService, RecordAccessService>();
builder.Services.AddScoped<IHealthRecordService, HealthRecordService>();

// Display times in the clinic's time zone (stored in UTC).
builder.Services.AddSingleton(new ClinicTime(builder.Configuration["Clinic:TimeZone"] ?? "Asia/Dhaka"));

// ---------- Authentication (cookie based) ----------
builder.Services
    .AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
    .AddCookie(options =>
    {
        options.LoginPath = "/Account/Login";
        options.LogoutPath = "/Account/Logout";
        options.AccessDeniedPath = "/Account/Login";
        options.ExpireTimeSpan = TimeSpan.FromHours(8);
        options.SlidingExpiration = true;
        options.Cookie.HttpOnly = true;
        options.Cookie.SecurePolicy = CookieSecurePolicy.Always;
        options.Cookie.SameSite = SameSiteMode.Lax;
    });
builder.Services.AddAuthorization();

// ---------- MVC ----------
builder.Services.AddControllersWithViews();

var app = builder.Build();

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Home/Error");
    app.UseHsts();
}

app.UseHttpsRedirection();
app.UseStaticFiles();

app.UseRouting();

app.UseAuthentication();
app.UseAuthorization();

// Checks the MongoDB cluster connection, creates indexes and, in Development only, demo data.
await DbSeeder.SeedAsync(app.Services, app.Configuration, app.Environment.IsDevelopment());

app.MapControllerRoute(
    name: "default",
    pattern: "{controller=Home}/{action=Index}/{id?}");

app.Run();
