namespace MediTrack.Web.Settings;

/// <summary>
/// Bound from the "MongoDb" section of configuration.
/// The connection string is a secret: set it with user-secrets (development) or the
/// environment variable MongoDb__ConnectionString (deployment), never in appsettings.json.
/// </summary>
public class MongoDbSettings
{
    /// <summary>e.g. mongodb+srv://USER:PASSWORD@cluster0.xxxxx.mongodb.net/?retryWrites=true&amp;w=majority</summary>
    public string ConnectionString { get; set; } = string.Empty;

    public string DatabaseName { get; set; } = "meditrack";

    /// <summary>Shown in the cluster's logs and Atlas metrics, so the team can see which app connected.</summary>
    public string ApplicationName { get; set; } = "MediTrak";

    /// <summary>
    /// Pin MongoDB's Stable API v1 (recommended by Atlas). Requires MongoDB 5.0+;
    /// set to false only for an older local server.
    /// </summary>
    public bool UseStableApi { get; set; } = true;

    /// <summary>How long to wait for the cluster before giving up (the driver default is 30 s).</summary>
    public int ServerSelectionTimeoutSeconds { get; set; } = 10;

    public string UsersCollectionName { get; set; } = "users";
    public string EncountersCollectionName { get; set; } = "encounters";
    public string MedicalHistoryCollectionName { get; set; } = "medicalHistory";
    public string HospitalsCollectionName { get; set; } = "hospitals";
    public string DepartmentsCollectionName { get; set; } = "departments";
    public string PharmaciesCollectionName { get; set; } = "pharmacies";
    public string DoctorProfilesCollectionName { get; set; } = "doctorProfiles";
    public string PatientProfilesCollectionName { get; set; } = "patientProfiles";
    public string NotificationsCollectionName { get; set; } = "notifications";
    public string AvailabilityTemplatesCollectionName { get; set; } = "availabilityTemplates";
    public string SlotsCollectionName { get; set; } = "slots";
    public string AppointmentsCollectionName { get; set; } = "appointments";
    public string WaitlistEntriesCollectionName { get; set; } = "waitlistEntries";
    public string RemindersCollectionName { get; set; } = "reminders";
    public string QueueTokensCollectionName { get; set; } = "queueTokens";
    public string QueueCountersCollectionName { get; set; } = "queueCounters";
    public string MedicinesCollectionName { get; set; } = "medicines";
    public string InventoryBatchesCollectionName { get; set; } = "inventoryBatches";
    public string StockSettingsCollectionName { get; set; } = "stockSettings";
    public string PharmacistProfilesCollectionName { get; set; } = "pharmacistProfiles";
    public string PrescriptionsCollectionName { get; set; } = "prescriptions";
    public string DrugInteractionsCollectionName { get; set; } = "drugInteractions";
    public string AccessConsentsCollectionName { get; set; } = "accessConsents";
    public string AccessLogsCollectionName { get; set; } = "accessLogs";
    public string FeedbackCollectionName { get; set; } = "feedback";
    public string LabOrdersCollectionName { get; set; } = "labOrders";
    public string PharmacyOrdersCollectionName { get; set; } = "pharmacyOrders";
}
