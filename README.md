# MediTrak – ASP.NET Core MVC + MongoDB

Hospital & Doctor Appointment Management (CSE470). Implemented so far:

| Module | Status |
|---|---|
| Login / logout (supporting, not a counted feature) | Done |
| **F8 – Patient Health Record & Medical History** | Done (this branch) |

## Stack
- **Backend:** ASP.NET Core MVC (.NET 10), C#
- **Frontend:** Razor views + Bootstrap 5.3 + vanilla JavaScript
- **Database:** MongoDB Atlas cluster (or any MongoDB 5.0+), official `MongoDB.Driver` 3.x
- **Auth:** cookie authentication with role claims; passwords hashed with ASP.NET Core `PasswordHasher` (PBKDF2)

## Folder structure and MVC mapping

```
Controllers/            C – thin: check role and input, call a service, return a view
  AccountController.cs      login / logout
  HomeController.cs         dashboard
  HealthRecordController.cs F8: patient search, record, visits, medical history
Models/                 M – MongoDB documents
  User.cs, Role.cs
  Encounter.cs, VitalSigns.cs        F8 visit record
  MedicalHistoryItem.cs              F8 allergy / chronic condition / surgery
  ClinicalCodes.cs                   ICD-10 validation shared by forms and services
  ViewModels/                        LoginViewModel, HealthRecordViewModels
Views/                  V – Razor + Bootstrap, no business rules
  HealthRecord/Patients, Record, _HistorySection, Visit, VisitForm, HistoryForm
  Shared/_Layout, _StatusMessage, RecordProblem, Error
Services/               M – business rules
  AuthService               login rules, lockout
  HealthRecordService       every F8 rule (24-hour edit window, validation, duplicates, timeline)
  RecordAccessPolicy        who may see a record (replaced by F12 consent later)
Repositories/           M – every MongoDB query (User, Encounter, MedicalHistory)
Data/
  MongoDbContext.cs         cluster client (Stable API, timeouts) + typed collections
  MongoConnectionCheck.cs   startup ping with clear error messages
  DbSeeder.cs               indexes + development demo data
Infrastructure/         ClinicTime (UTC ↔ Asia/Dhaka), ClaimsPrincipal → RecordActor
Settings/MongoDbSettings.cs
wwwroot/js/             login.js, health-record.js
```

Request flow (F8, saving a visit): `VisitForm.cshtml` → `HealthRecordController.NewVisit` (validates the
`EncounterFormViewModel`) → `HealthRecordService.CreateEncounterAsync` (role, access and clinical rules) →
`EncounterRepository.CreateAsync` → MongoDB `encounters` collection → redirect to `Visit`.

## 1. Connect to the MongoDB cluster

The connection string is a **secret**: it is not in `appsettings.json` and must never be committed.

**Atlas setup (one person, once):**
1. Create a cluster (the free M0 tier is enough).
2. **Security → Database Access:** create one database user per team member (role: *Read and write to any database*).
3. **Security → Network Access:** add each member's IP address (or `0.0.0.0/0` temporarily while developing).
4. **Connect → Drivers → C#/.NET:** copy the connection string.

**Every team member, in the project folder:**
```bash
dotnet user-secrets set "MongoDb:ConnectionString" "mongodb+srv://USER:PASSWORD@cluster0.xxxxx.mongodb.net/?retryWrites=true&w=majority"
dotnet user-secrets list      # check it was saved
```
- The project already has a `UserSecretsId`, so `dotnet user-secrets init` is not needed.
- If the password contains `@ : / ? # %`, URL-encode it (`@` → `%40`, `#` → `%23`).
- Optional: work in your own database so half-finished data doesn't affect teammates:
  `dotnet user-secrets set "MongoDb:DatabaseName" "meditrack_dev_yourname"`. Use the shared `meditrack` database for demos.
- Deployment / CI: set the environment variable `MongoDb__ConnectionString` instead.
- Visual Studio: right-click the project → **Manage User Secrets** →
  `{ "MongoDb": { "ConnectionString": "mongodb+srv://..." } }`

Other settings (in `appsettings.json` → `MongoDb`): `DatabaseName` (default `meditrack`), `ApplicationName`,
`UseStableApi` (true; set false only for a MongoDB server older than 5.0), `ServerSelectionTimeoutSeconds` (10).

**On startup the app pings the cluster** and stops with a plain explanation if something is wrong:

| Message starts with | Fix |
|---|---|
| `MongoDb:ConnectionString is not set` | Run the `dotnet user-secrets set` command above |
| `...is not a valid MongoDB connection string` | Check it starts with `mongodb+srv://`; URL-encode special characters in the password |
| `MongoDB refused the login` | Wrong user/password, or the user doesn't exist in Database Access |
| `Could not reach MongoDB` | Add your IP in Network Access; check the cluster isn't paused; check your network allows port 27017 |

A successful start logs: `Connected to MongoDB (cluster0.xxxxx.mongodb.net), database 'meditrack'.`

## 2. Run

```bash
dotnet restore
dotnet dev-certs https --trust     # Windows; on WSL run without --trust and accept the browser warning
dotnet run
```
Open **https://localhost:5000**. HTTPS is required: the login cookie is HTTPS-only.

Development demo accounts (created on first run, only in Development):

| Role | Email | Password |
|---|---|---|
| Admin | admin@meditrack.local | Admin@12345 |
| Doctor | doctor@meditrack.local | Doctor@12345 |
| Patient | patient@meditrack.local | Patient@12345 |

The demo patient starts with a severe penicillin allergy and type 2 diabetes in their history.

## 3. F8 – Patient Health Record & Medical History

**Who can do what**

| Role | Can |
|---|---|
| Doctor | Search patients, open any patient's record, record visits, add allergies / chronic conditions / surgeries, edit their own entries within 24 h, mark entries resolved |
| Patient | View their own record only (read-only) |
| Receptionist, Pharmacist, Admin | No access to clinical records |

Until F12 (consent) is built, `DefaultRecordAccessPolicy` lets any doctor open any patient's record. F12 will
replace that class without changing `HealthRecordService`.

**Business rules** (all in `HealthRecordService`; the 24-hour rule is also enforced in the database update filter):
1. Only the doctor who created a visit record can edit it, and only within **24 hours** of creating it; then it is locked.
2. The same applies to history entries; after 24 hours a correction must be a new entry.
3. Any doctor can mark an active allergy/condition as **resolved**; it stays visible in the history and timeline.
4. Diagnosis codes must be valid **ICD-10** (e.g. `J06.9`, `E11`, `S52.501`) and are stored upper-case.
5. Visit and onset dates cannot be in the future.
6. Blood pressure needs both values, with systolic above diastolic; vitals must be in realistic ranges.
7. A patient cannot have two **active** entries of the same type with the same description (case-insensitive) –
   checked in the service and by a unique partial index.
8. Allergies require a severity; severity and reaction are cleared for other types.
9. Active allergies are shown in a red banner on every record page, and `GetActiveAllergiesAsync` is ready for F18.
10. Times are stored in UTC and shown in Asia/Dhaka time.

**MongoDB collections:** `encounters`, `medicalHistory` (plus `users`). Indexes are created at startup by `DbSeeder`.

### Test cases (manual)

| # | Steps | Expected |
|---|---|---|
| T1 | Log in as doctor → Patient records → search "demo" | Demo Patient listed |
| T2 | Open the record | Red banner: Penicillin · Severe; timeline shows the allergy and diabetes |
| T3 | New visit with valid data, code `j06.9` | Saved; code shown as `J06.9`; "Editable until" shown |
| T4 | New visit with code `XYZ` | Rejected: "Enter a valid ICD-10 code" |
| T5 | New visit with BP 80/120 | Rejected: systolic must be higher |
| T6 | New visit with only systolic BP | Rejected: enter both or neither |
| T7 | New visit dated tomorrow | Rejected: cannot be in the future |
| T8 | Edit the visit from T3 | Saved, "last edited" shown |
| T9 | Edit a visit older than 24 h (e.g. change `createdAt` in Atlas to 2 days ago) | Edit button hidden; direct URL redirects with "locked" message |
| T10 | Log in as a second doctor, open a visit by the first doctor | No Edit button; "Only Dr … can edit" |
| T11 | Add allergy "penicillin" (lower-case) to the demo patient | Rejected as duplicate of the active entry |
| T12 | Add allergy without severity | Rejected: choose severity |
| T13 | Resolve the diabetes entry | Marked Resolved, greyed out, still in history and timeline |
| T14 | Add "Type 2 diabetes mellitus" again after T13 | Allowed (the old one is resolved) |
| T15 | Edit the seeded penicillin entry (created 2 days ago) | Not allowed: locked |
| T16 | Log in as patient → My health record | Own record, read-only, no add/edit buttons |
| T17 | As patient, open `/HealthRecord/Record/<another patient's id>` | 403 "You do not have access" |
| T18 | As admin, open `/HealthRecord/Patients` | Access denied: sent back to the dashboard |
| T19 | Open `/HealthRecord/Record/not-an-id` | 404 "Patient not found" |
| T20 | Wrong password in the connection string, then `dotnet run` | App stops with "MongoDB refused the login…" |

## Unit tests

All tests are in `tests/`, separate from the app.

```bash
python3 tests/run_tests.py              # every test, one by one; log saved in tests/logs/
python3 tests/run_tests.py Encounter    # only tests whose name contains "Encounter"
dotnet test tests/MediTrak.Tests        # quick run, all at once
```

The repository tests use a throw-away database on `mongodb://localhost:27017` (or `MEDITRAK_TEST_MONGO`) and drop it
afterwards. They are skipped if no server is running, and never use the app's connection string.

## Database setup

`database/setup-database.js` creates the collections, validation rules and indexes. It is safe to run again:

```bash
mongosh "<connection string>" --file database/setup-database.js
```

## Third-party packages
| Package | Purpose |
|---|---|
| MongoDB.Driver | MongoDB access from C# |
| xunit.v3, NSubstitute (tests only) | Unit tests and test doubles |
| Bootstrap 5.3 (CDN) | Layout and form styling |
