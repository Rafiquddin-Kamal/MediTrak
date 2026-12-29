using MediTrack.Web.Models;
using MediTrack.Web.Settings;
using Microsoft.Extensions.Options;
using MongoDB.Bson;
using MongoDB.Driver;

namespace MediTrack.Web.Data;

/// <summary>
/// Single access point to the MongoDB cluster. Each model gets a typed collection here.
/// Registered as a singleton: MongoClient is thread-safe and keeps its own connection pool.
/// Add new collections (Appointments, Slots, Prescriptions...) as the project grows.
/// </summary>
public class MongoDbContext
{
    private readonly MongoDbSettings _settings;

    public IMongoClient Client { get; }
    public IMongoDatabase Database { get; }

    /// <summary>Host names only (no user name or password), safe to write to logs.</summary>
    public string ServerDescription { get; }

    public string DatabaseName => _settings.DatabaseName;

    public MongoDbContext(IOptions<MongoDbSettings> options)
    {
        _settings = options.Value;

        if (string.IsNullOrWhiteSpace(_settings.ConnectionString))
        {
            throw new InvalidOperationException(
                "MongoDb:ConnectionString is not set. Store your cluster connection string as a user secret, from the project folder:\n" +
                "  dotnet user-secrets set \"MongoDb:ConnectionString\" \"mongodb+srv://USER:PASSWORD@cluster0.xxxxx.mongodb.net/?retryWrites=true&w=majority\"\n" +
                "or set the environment variable MongoDb__ConnectionString. See README.md.");
        }

        if (string.IsNullOrWhiteSpace(_settings.DatabaseName))
            throw new InvalidOperationException("MongoDb:DatabaseName is not set.");

        MongoUrl url;
        try
        {
            url = new MongoUrl(_settings.ConnectionString);
        }
        catch (Exception ex) when (ex is MongoConfigurationException or ArgumentException or FormatException)
        {
            throw new InvalidOperationException(
                "MongoDb:ConnectionString is not a valid MongoDB connection string. It must start with mongodb+srv:// (Atlas) " +
                "or mongodb://. If the password contains special characters such as @ : / ? # %, URL-encode them " +
                "(for example @ becomes %40).", ex);
        }

        var clientSettings = MongoClientSettings.FromUrl(url);
        clientSettings.ApplicationName = _settings.ApplicationName;
        clientSettings.ServerSelectionTimeout = TimeSpan.FromSeconds(Math.Max(1, _settings.ServerSelectionTimeoutSeconds));
        if (_settings.UseStableApi)
            clientSettings.ServerApi = new ServerApi(ServerApiVersion.V1);

        Client = new MongoClient(clientSettings);
        Database = Client.GetDatabase(_settings.DatabaseName);
        ServerDescription = string.Join(", ", url.Servers.Select(s => s.Host));
    }

    /// <summary>Round-trip to the cluster; throws if it cannot be reached or the login is refused.</summary>
    public Task PingAsync(CancellationToken cancellationToken = default) =>
        Database.RunCommandAsync<BsonDocument>(new BsonDocument("ping", 1), cancellationToken: cancellationToken);

    public IMongoCollection<User> Users =>
        Database.GetCollection<User>(_settings.UsersCollectionName);

    public IMongoCollection<Encounter> Encounters =>
        Database.GetCollection<Encounter>(_settings.EncountersCollectionName);

    public IMongoCollection<MedicalHistoryItem> MedicalHistory =>
        Database.GetCollection<MedicalHistoryItem>(_settings.MedicalHistoryCollectionName);

    public IMongoCollection<Hospital> Hospitals =>
        Database.GetCollection<Hospital>(_settings.HospitalsCollectionName);

    public IMongoCollection<Department> Departments =>
        Database.GetCollection<Department>(_settings.DepartmentsCollectionName);

    public IMongoCollection<Pharmacy> Pharmacies =>
        Database.GetCollection<Pharmacy>(_settings.PharmaciesCollectionName);

    public IMongoCollection<DoctorProfile> DoctorProfiles =>
        Database.GetCollection<DoctorProfile>(_settings.DoctorProfilesCollectionName);

    public IMongoCollection<PatientProfile> PatientProfiles =>
        Database.GetCollection<PatientProfile>(_settings.PatientProfilesCollectionName);

    public IMongoCollection<Notification> Notifications =>
        Database.GetCollection<Notification>(_settings.NotificationsCollectionName);

    public IMongoCollection<AvailabilityTemplate> AvailabilityTemplates =>
        Database.GetCollection<AvailabilityTemplate>(_settings.AvailabilityTemplatesCollectionName);

    public IMongoCollection<Slot> Slots =>
        Database.GetCollection<Slot>(_settings.SlotsCollectionName);

    public IMongoCollection<Appointment> Appointments =>
        Database.GetCollection<Appointment>(_settings.AppointmentsCollectionName);

    public IMongoCollection<Feedback> Feedback =>
        Database.GetCollection<Feedback>(_settings.FeedbackCollectionName);

    public IMongoCollection<LabOrder> LabOrders =>
        Database.GetCollection<LabOrder>(_settings.LabOrdersCollectionName);

    public IMongoCollection<Reminder> Reminders =>
        Database.GetCollection<Reminder>(_settings.RemindersCollectionName);

    public IMongoCollection<WaitlistEntry> WaitlistEntries =>
        Database.GetCollection<WaitlistEntry>(_settings.WaitlistEntriesCollectionName);

    public IMongoCollection<QueueToken> QueueTokens =>
        Database.GetCollection<QueueToken>(_settings.QueueTokensCollectionName);

    public IMongoCollection<QueueCounter> QueueCounters =>
        Database.GetCollection<QueueCounter>(_settings.QueueCountersCollectionName);

    public IMongoCollection<Medicine> Medicines =>
        Database.GetCollection<Medicine>(_settings.MedicinesCollectionName);

    public IMongoCollection<InventoryBatch> InventoryBatches =>
        Database.GetCollection<InventoryBatch>(_settings.InventoryBatchesCollectionName);

    public IMongoCollection<StockSetting> StockSettings =>
        Database.GetCollection<StockSetting>(_settings.StockSettingsCollectionName);

    public IMongoCollection<PharmacistProfile> PharmacistProfiles =>
        Database.GetCollection<PharmacistProfile>(_settings.PharmacistProfilesCollectionName);

    public IMongoCollection<Prescription> Prescriptions =>
        Database.GetCollection<Prescription>(_settings.PrescriptionsCollectionName);

    public IMongoCollection<DrugInteraction> DrugInteractions =>
        Database.GetCollection<DrugInteraction>(_settings.DrugInteractionsCollectionName);

    public IMongoCollection<PharmacyOrder> PharmacyOrders =>
        Database.GetCollection<PharmacyOrder>(_settings.PharmacyOrdersCollectionName);

    public IMongoCollection<AccessConsent> AccessConsents =>
        Database.GetCollection<AccessConsent>(_settings.AccessConsentsCollectionName);

    public IMongoCollection<AccessLog> AccessLogs =>
        Database.GetCollection<AccessLog>(_settings.AccessLogsCollectionName);

    public IMongoCollection<DoctorLeaveCase> DoctorLeaveCases =>
        Database.GetCollection<DoctorLeaveCase>("doctorLeaveCases");

    public IMongoCollection<DoctorLeavePeriod> DoctorLeavePeriods =>
        Database.GetCollection<DoctorLeavePeriod>("doctorLeavePeriods");
}
