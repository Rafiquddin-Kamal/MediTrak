# MediTrak – ASP.NET Core MVC + MongoDB

Hospital & Doctor Appointment Management (CSE470). Patients find and book doctors, doctors record visits and
prescribe, and pharmacists fill the prescriptions, across a small network of hospitals.

**Contents:** [The 20 features](#the-20-features) · [1. Install the dependencies](#1-install-the-dependencies)
([Windows](#windows) · [macOS](#macos)) · [2. Connect to MongoDB](#2-connect-to-the-mongodb-cluster) · [3. Run](#3-run) ·
[4. Tests](#4-unit-tests) · [5. Instructions for AI agents](#5-instructions-for-ai-agents) ·
[Project structure](#folder-structure-and-mvc-mapping) · [F8 reference](#f8--patient-health-record--medical-history) ·
[F2 reference](#f2--online-appointment-booking) · [F4 reference](#f4--smart-doctor-search--earliest-slot-finder) · [F5 reference](#f5--waitlist--auto-slot-allocation) · [F9 reference](#f9--lab-test-ordering--result-review) · [F13 reference](#f13--patient-feedback--ratings) · [F14 reference](#f14--appointment-confirmation--reminders) · [Next: F10 plan](#next-feature--f10-queue--token-management)

## The 20 features

Exactly 20, approved by the team: do not add, remove or renumber them without a team decision. Login and logout
are built but do not count as a feature.

Roles: **Patient, Doctor, Receptionist, Pharmacist, Admin**, plus automated background jobs.


### Authentication and registration – Work plan

**Existing:** Login, logout, cookie authentication, password hashing, account lockout, and role-based authorization.

**Missing:** Public patient registration.

### Registration implementation progress

- [x] RegisterViewModel with validation.
- [x] GET and POST Register actions.
- [x] Patient-only public registration.
- [x] Duplicate email validation.
- [x] Register Razor view.
- [x] Sign Up link on Login page.
- [x] Application build successful.
- [x] Automated tests: 243 passed, 0 failed, 0 errors (at the time; 433 after F2).


### Registration – Manual verification

- [x] Registration page opens successfully.
- [x] New Patient account can be registered.
- [x] Newly registered Patient can log in.
- [x] Application builds successfully.
- [x] Automated tests: 243 passed, 0 failed (at the time; 433 after F2).
- [x] Server-side validation works without the missing validation partial.
- [x] Duplicate email and invalid-input testing.
- [ ] Shared MongoDB Atlas connection verified.
- [x] Mismatched password confirmation is rejected.

**Security:** Public users cannot select privileged roles.

### Current Development Database

- [x] Local MongoDB connection configured through User Secrets.
- [x] Application successfully connects to localhost.
- [x] Homepage loads successfully.
- [ ] Shared MongoDB Atlas connection (deferred).


### Module 1 – Provider & Scheduling (Member 1)
| ID | Feature | Rules / acceptance criteria | Sprint | Status |
|---|---|---|---|---|
| F1 | Doctor Availability Scheduling | Weekly templates (day, hours, slot length, breaks) per hospital generate bookable slots; overlapping times across hospitals are rejected. | 1 | **Done** |
| F2 | Online Appointment Booking | Slot reserved in a transaction, so no double booking; at most one active booking per patient per doctor per day; patients blocked by F3 cannot book. | 1 | **Done** |
| F3 | Cancellation, Rescheduling & No-Show Policy | No changes within 2 h of the start; cancellation within 24 h (but outside 2 h) is late; at most 2 reschedules; 3 no-shows or late cancellations in 30 days block booking for 7 days. | 2 | **Implemented** |
| F4 | Smart Doctor Search & Earliest-Slot Finder | Filter by specialty, hospital, fee and date; show only verified doctors who are not on leave and have open slots; rank by earliest slot, then rating; one-click "book earliest available". | 2 | **Implemented; pending browser check** |
| F5 | Waitlist & Auto Slot Allocation | A freed slot is offered to the first in line with a 15-minute hold, then passes to the next; accepting books the slot. | 3 | **Implemented; pending browser check** |
| F6 | Doctor Credential Verification | Admin review: Pending → Approved / Rejected (with reason) / Suspended; only Approved doctors can publish slots; expired licences auto-suspend and flag future bookings. | 3 | **Implemented; pending browser verification** |
| F7 | Doctor Leave & Bulk Rescheduling | Leave blocks overlapping open slots, flags affected future bookings, notifies patients with up to 3 nearest valid alternatives or cancellation; unresolved after 24 h → escalated to Admin. | 4 | **Implemented; pending browser verification** |

### Module 2 – Visit & Clinical (Member 2)
| ID | Feature | Rules / acceptance criteria | Sprint | Status |
|---|---|---|---|---|
| F8 | Patient Health Record & Medical History | Per-visit notes, vitals and ICD-10 diagnosis; allergies, conditions and surgeries as a timeline; only the treating doctor can edit, only within 24 h. Allergy data feeds F18. | 1 | **Done** |
| F9 | Lab Test Ordering & Result Review | Ordered → Sample Collected → Result Uploaded → Reviewed; PDF/image upload with type and size validation; outside reports uploaded by patients go to doctor review; access checked by F12. | 3 | **Implemented; pending browser check** |
| F10 | Queue & Token Management | Token at check-in; live queue position and estimated wait; emergency priority. | 1 | **Implemented; pending local verification** |
| F11 | Visit Status Tracking | Booked → Confirmed → Checked-in → In Consultation → Completed / Cancelled / No-show; patient confirmation; automatic no-show 15 minutes after start for appointments not checked in. | 2 | **Core implemented; remaining transitions pending** |
| F12 | Record Access Consent & Audit Log | Patient grants or revokes a doctor's access; every record view is checked and logged; the patient sees the log. | 2 | **Implemented; pending browser check** |
| F13 | Patient Feedback & Ratings | Only after a Completed visit; one review per visit; admin moderation; doctor's average rating recalculated. | 4 | **Implemented; pending browser check** |
| F14 | Appointment Confirmation & Reminders | A 24 h reminder asks the patient to confirm; unconfirmed 2 h before the start → auto-cancel and slot to waitlist (F5); reminders cancelled when the appointment changes; in-app inbox. | 3 | **Implemented; pending browser check** |

### Module 3 – Prescription & Pharmacy (Member 3)
| ID | Feature | Rules / acceptance criteria | Sprint | Status |
|---|---|---|---|---|
| F15 | Medicine Catalog & Pharmacy Inventory | Generic, brand, strength, form; stock by batch with expiry; low-stock alerts; expired batches cannot be dispensed. | 1 | **Done** |
| F16 | Prescription-Based Pharmacy Matching | Rank pharmacies by the share of a prescription they can fill from non-expired stock; suggest a same-generic, same-strength substitute when a brand is out of stock. | 2 | **Done** |
| F17 | E-Prescription Management | Created from a visit (dosage, frequency, duration, quantity); PDF with a verification code; edits create a new version. | 1 | **Done** |
| F18 | Drug Interaction & Allergy Alerts | Check against patient allergies (F8) and an interaction table; severity-based alert the doctor must acknowledge before saving. | 2 | **Done** |
| F19 | Prescription Fulfilment & Pharmacy Orders | Pharmacist verifies the code; partial fills allowed; stock deducted earliest-expiry-first in one transaction; order status tracked. | 3 | **Done** |
| F20 | Hospital Analytics & Reports | No-show rate, appointments by department, peak hours and top medicines for a date range; CSV/PDF export. | 4 | **Done** |

## 1. Install the dependencies

| Dependency | Needed for | Required? |
|---|---|---|
| Git | Getting the code | Yes |
| .NET **10** SDK | Building and running the app | Yes |
| MongoDB | Database | Yes: a shared **Atlas** cluster (nothing to install) or a local server |
| Local MongoDB 8 | Working offline; the repository tests (skipped without it) | Optional |
| `mongosh` | Running `database/setup-database.js`, inspecting data | Optional |
| Python 3 | The one-by-one test runner | Optional |
| Docker Desktop | Alternative way to run local MongoDB | Optional |
| VS Code + C# Dev Kit, or an IDE | Editing | Recommended |

NuGet packages are downloaded by `dotnet restore`, and Bootstrap loads from a CDN. **Node.js is not needed.**

### Windows

Windows 10/11, in **PowerShell**. `winget` is built in; if it is missing, install *App Installer* from the Microsoft Store.

**1. Git**
```powershell
winget install --id Git.Git -e
```
**2. .NET 10 SDK**
```powershell
winget install --id Microsoft.DotNet.SDK.10 -e
```
**Close and reopen PowerShell**, then check both:
```powershell
git --version
dotnet --list-sdks       # must include a line starting with 10.
```
**3. Download the project and its NuGet packages**
```powershell
git clone https://github.com/Rafiquddin-Kamal/MediTrak.git
cd MediTrak
dotnet restore
```
**4. Trust the HTTPS certificate** (once; choose *Yes* in the popup)
```powershell
dotnet dev-certs https --trust
```
**5. Editor (recommended)**
```powershell
winget install --id Microsoft.VisualStudioCode -e
```
Then install the **C# Dev Kit** extension. For full Visual Studio, use a version that supports .NET 10 (Visual Studio 2026).

**6. Local MongoDB (optional; skip if you only use Atlas)** – choose **one**, because both use port 27017:
```powershell
# a) Windows service, starts automatically
winget install --id MongoDB.Server -e

# b) or Docker: install, start Docker Desktop, then run from the project folder
winget install --id Docker.DockerDesktop -e
docker compose up -d
```
**7. mongosh (optional)** – reopen PowerShell, then check; the second line needs a local server and should print `ok: 1`:
```powershell
winget install --id MongoDB.Shell -e
mongosh --eval "db.runCommand({ ping: 1 })"
```
**8. Python (optional)**
```powershell
winget install --id Python.Python.3.13 -e
py --version
```
Next: [connect to MongoDB](#2-connect-to-the-mongodb-cluster).

### macOS

Intel or Apple Silicon, in **Terminal**.

**1. Homebrew** (package manager). Paste the install command from [brew.sh](https://brew.sh), run the *Next steps*
lines it prints, then check with `brew --version`.

**2. Git**
```bash
brew install git
```
**3. .NET 10 SDK** – keep the `@10`; plain `dotnet-sdk` installs .NET 11:
```bash
brew install --cask dotnet-sdk@10
```
**Open a new Terminal window**, then check both:
```bash
git --version
dotnet --list-sdks       # must include a line starting with 10.
```
**4. Download the project and its NuGet packages**
```bash
git clone https://github.com/Rafiquddin-Kamal/MediTrak.git
cd MediTrak
dotnet restore
```
**5. Trust the HTTPS certificate** (once; enter your Mac password when asked)
```bash
dotnet dev-certs https --trust
```
**6. Free port 5000.** macOS's AirPlay Receiver uses it. Turn off **System Settings → General → AirDrop & Handoff →
AirPlay Receiver**, or run the app on [another port](#3-run).

**7. Editor (recommended)**
```bash
brew install --cask visual-studio-code
```
Then install the **C# Dev Kit** extension. (Visual Studio for Mac is discontinued; JetBrains Rider also works.)

**8. Local MongoDB (optional; skip if you only use Atlas)** – choose **one**, because both use port 27017:
```bash
# a) Homebrew service, starts automatically
brew tap mongodb/brew
brew install mongodb-community@8.0
brew services start mongodb-community@8.0

# b) or Docker: install, start Docker Desktop, then run from the project folder
brew install --cask docker-desktop
docker compose up -d
```
**9. mongosh (optional)** – the second line needs a local server and should print `ok: 1`:
```bash
brew install mongosh
mongosh --eval "db.runCommand({ ping: 1 })"
```
**10. Python (optional)**
```bash
brew install python@3.13
python3 --version
```

<details>
<summary>Linux / WSL (Ubuntu)</summary>

```bash
sudo add-apt-repository ppa:dotnet/backports     # Ubuntu 22.04 / 24.04 only
sudo apt update && sudo apt install -y git dotnet-sdk-10.0 python3
git clone https://github.com/Rafiquddin-Kamal/MediTrak.git && cd MediTrak
dotnet restore && dotnet dev-certs https
```
On WSL, keep the project in the Linux file system (not `/mnt/c`) and accept the browser's certificate warning.
</details>

## 2. Connect to the MongoDB cluster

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

**Using a local MongoDB instead of Atlas:**
```bash
dotnet user-secrets set "MongoDb:ConnectionString" "mongodb://localhost:27017"
```
Booking (F2), and later F5, F7 and F19, use transactions, which need a **replica set**. Atlas already is one. Locally:
- **Docker:** `docker compose up -d` starts a single-node replica set (`rs0`) and initiates it automatically. Connect with
  `mongodb://localhost:27017/?directConnection=true`.
- **Installed server:** add `replication:` / `  replSetName: rs0` to `mongod.conf` (or start `mongod --replSet rs0`), restart it,
  run `mongosh --eval "rs.initiate()"` once, and use the same `?directConnection=true` connection string.

On a standalone server the app still runs, but booking is refused with a message explaining that a replica set is needed.

### Create the collections and validation rules (recommended)

Needs `mongosh`. Safe to run again: it creates the collections, validation rules and indexes and deletes nothing.
```bash
mongosh "<connection string>" --file database/setup-database.js
```

## 3. Run

The same on Windows and macOS, from the project folder:
```bash
dotnet run
```
Open **https://localhost:5000**. HTTPS is required: the login cookie is HTTPS-only. If port 5000 is taken:
```bash
dotnet run -- --urls https://localhost:7080
```

Development demo accounts (created on first run, only in Development):

| Role | Email | Password |
|---|---|---|
| Admin | admin@meditrack.local | Admin@12345 |
| Doctor | doctor@meditrack.local | Doctor@12345 |
| Doctor (Dr. Rafiq, Cardiology) | rafiq@meditrack.local | Rafiq@12345 |
| Doctor (Dr. Mushfiq, Orthopedics) | mushfiq@meditrack.local | Mushfiq@12345 |
| Patient | patient@meditrack.local | Patient@12345 |
| Receptionist | receptionist@meditrack.local | Receptionist@12345 |
| Pharmacist (MediTrak Demo Pharmacy) | pharmacist@meditrack.local | Pharmacist@12345 |
| Pharmacist (MediTrak Gulshan Pharmacy) | pharmacist2@meditrack.local | Pharmacist@12345 |

The demo patient starts with a severe penicillin allergy and type 2 diabetes in their history. Each demo doctor gets a weekly
schedule at MediTrak Demo Hospital the first time (only if they have none), and their slots for the next 14 days are generated
on every start, so booking can be tried straight away:

| Doctor | Days | Hours (clinic time) | Slot | Break | Fee |
|---|---|---|---|---|---|
| Demo Doctor (General Medicine) | Sun–Thu | 09:00–13:00 | 30 min | 11:00–11:30 | ৳1,000 |
| Dr. Rafiq (Cardiology) | Sun, Tue, Thu | 14:00–17:00 | 30 min | 15:30–16:00 | ৳1,500 |
| Dr. Mushfiq (Orthopedics) | Sat, Mon, Wed | 10:00–13:00 | 20 min | – | ৳1,200 |

Specialty, department code and fee of a seeded doctor come from `SeedUsers` in `appsettings.Development.json`; schedules from
`DbSeeder.DemoSchedules`.

## 4. Unit tests

All tests are in `tests/`, separate from the app. The first command is the same on every system; the others need Python.

| | Windows | macOS / Linux |
|---|---|---|
| Every test at once (fast) | `dotnet run --project tests/MediTrak.Tests` | same |
| One by one, log in `tests/logs/` | `py tests\run_tests.py` | `python3 tests/run_tests.py` |
| Only names containing "Encounter" | `py tests\run_tests.py Encounter` | `python3 tests/run_tests.py Encounter` |

Do not use `dotnet test`: with this test setup it stops with a VSTest error on the .NET 10 SDK.

The repository tests use a throw-away database on `mongodb://localhost:27017` (or `MEDITRAK_TEST_MONGO`) and drop it
afterwards. They are skipped if no server is running, and never use the app's connection string.

The booking tests (F2) need transactions, so they are skipped on a standalone server. To run them, point the tests at a
replica set, for example the Docker container above:
```bash
MEDITRAK_TEST_MONGO="mongodb://localhost:27017/?directConnection=true" dotnet run --project tests/MediTrak.Tests
```
(PowerShell: `$env:MEDITRAK_TEST_MONGO="mongodb://localhost:27017/?directConnection=true"` first.)

## 5. Instructions for AI agents

For any AI coding agent, and equally for a teammate. Read this section and
[The 20 features](#the-20-features) before changing code. The feature tables are the specification.

### 5.1 Rules that must not be broken

1. **Course AI policy.** AI may assist, but students must design, implement and understand the code, and whole
   AI-generated modules may not be submitted as-is. Therefore:
   - build **one feature at a time, one step of 5.3 at a time**; after each step explain it and stop for the student's review;
   - never invent test results, Git history or sprint evidence;
   - at the end, give the student an entry for the SRS "AI Tool Usage Disclosure" table.
2. **MVC.** Models hold data, Services hold every business rule, Repositories hold every MongoDB query, Controllers stay
   thin, Views only display. Controllers never use `MongoDB.Driver`; Services never return Views; Views never call Services.
3. **Stack is fixed.** ASP.NET Core MVC (.NET 10), Razor, Bootstrap 5.3, vanilla JavaScript, MongoDB. No Node.js, Express,
   React, jQuery or Python web frameworks.
4. **Packages.** No library that implements a whole feature (such as a booking engine). Ask before adding one, then list it
   under [Third-party packages](#third-party-packages).
5. **Do not guess.** If a rule is missing or listed in 5.6, ask. If nobody can answer, take the simplest option, make
   it a named constant, and report it.
6. **Out of scope:** hospital/department CRUD (seed them), video consultation, payments, referrals, refill reminders, a separate
   doctor dashboard, an AI symptom checker.
7. **Secrets** go in user-secrets only. Do not commit, push or alter the shared database unless asked.

### 5.2 Conventions in this codebase

- The namespace is `MediTrack.Web` (with a **c**), although the repository and project file are named `MediTrak`.
- **Copy the F8 pattern:** `HealthRecordController` → `IHealthRecordService` → `IEncounterRepository` → `MongoDbContext`.
- **Ids** are `string` with `[BsonId]` / `[BsonRepresentation(BsonType.ObjectId)]`. Check ids from URLs before querying.
- **Patient and doctor ids are `users` ids** (F8 already stores them). Extra fields go in a profile document keyed by that id;
  never introduce a second patient or doctor id.
- **Enums** are stored as text with `[BsonRepresentation(BsonType.String)]`.
- **Time:** store UTC; take the time from the injected `TimeProvider`, never `DateTime.UtcNow`, so tests can control it; convert
  with `ClinicTime` (Asia/Dhaka). "Per day" rules mean the Dhaka day.
- **Results:** services return a result object (see `RecordResult<T>`) for expected failures instead of throwing.
- **Authorization:** `[Authorize(Roles = "...")]` on the controller, **and** an ownership check in the service. Every POST has
  `[ValidateAntiForgeryToken]`.
- **Race conditions** are stopped in the database (unique index, conditional update or transaction), not only by a prior check.
- **Transactions** need a replica set (see section 2).
- **New collections** are added in five places: model, `MongoDbSettings`, `MongoDbContext`, indexes in `DbSeeder`, and
  validator and indexes in `database/setup-database.js`. Changing a validated document, including adding an enum value, means updating that script too.
- `UserRepository.UpdateAsync` saves **only the login fields**; add a new method to save anything else.
- **Background jobs** are `BackgroundService` classes in `BackgroundServices/`. They are singletons, so create a DI scope per run.
  Put the rule in a service, and make it safe to run twice.

### 5.3 Steps for every feature

1. **Read** the feature's row above, its notes in 5.5 and the code it depends on. Check that its dependencies are built.
2. **Plan:** list the files to add or change, the rules, and any open questions. **Wait for approval.**
3. **Model:** document classes, collection and indexes.
4. **Repository:** interface and implementation, with only the queries needed.
5. **Service:** interface and implementation holding all the rules.
6. **Service tests:** normal, invalid and **boundary** cases for every rule (for example, cancelling 2 h 01 min before
   is allowed and 1 h 59 min before is rejected). Follow `tests/MediTrak.Tests/Services`. Add repository tests for unique indexes,
   conditional updates and transactions.
7. **Controller and ViewModels**, with controller tests, including a wrong role and another user's id.
8. **Views**, plus a link in `Views/Shared/_Layout.cshtml` for the right roles. JavaScript is for convenience; the server re-validates.
9. **Register** services and repositories in `Program.cs` (`Scoped`), and add demo data to `DbSeeder` (Development only).
10. **Verify:** `dotnet build`, then `dotnet run --project tests/MediTrak.Tests`, then try it in the browser as each role.
11. **Document:** set the feature's Status above, and add its manual test cases.
12. **Report** what works, what does not, any skipped tests and any assumptions. Suggest a commit message starting with the
    feature ID, such as `F2: prevent double booking with transactional slot reservation`.

**A feature is done when** every rule in its row is enforced in a service and tested, the build and all tests pass (including the
older ones), wrong roles are refused, and the student can explain the code.

### 5.4 Build order

| Stage | Build | Why |
|---|---|---|
| 0 | Foundation (below) | Shared by the other features |
| Sprint 1 | F1 → F2 → F10; F15 → F17 (F1, F2 and F8 are done; **F10 is next**, see its plan at the end) | Booking needs slots; tokens need appointments; prescriptions need medicines |
| Sprint 2 | F11 (remaining transitions) → F3 → F4; F12; F18 → F16 | F3 needs F11's no-show status |
| Sprint 3 | F6 → F5 → F14; F9; F19 | F14 releases slots to F5; F9 needs F12; F19 needs F17 |
| Sprint 4 | F7; F13; F20 | They use data from the earlier features |

**Foundation:** seed hospitals, departments and pharmacies; add demo Receptionist and Pharmacist accounts; add doctor and patient
profiles (specialty, department, fee, licence, verification status, rating; phone, date of birth, blocked-until); build a shared
`INotificationService` with an in-app inbox.

### 5.5 Build notes for each feature

The **Rules** are in the feature tables; these notes add where things go and what to watch for.
Collection and class names are suggestions from the team's class diagram.

| ID | Roles | Main classes | Build notes | Must-have tests |
|---|---|---|---|---|
| F1 | Doctor | `AvailabilityTemplate`, `Slot` (Open/Held/Booked/Blocked) | Generate slots for a limited period ahead. Generating twice must not duplicate: unique index on doctor + start. Only Approved doctors; seed demo doctors as Approved until F6. | Overlap at another hospital; back-to-back allowed; break skipped; generated twice |
| F2 | Patient, Receptionist | `Appointment`, `AppointmentStatus` | One transaction: conditionally change the slot Open → Booked, then insert the appointment. Back the per-day rule with a unique partial index. Define all the F11 statuses now. | Two simultaneous bookings, one wins; second the same day; blocked patient; past slot |
| F3 | Patient, Receptionist | `AppointmentService`, `AppointmentRepository`, `PatientProfileRepository` | Rescheduling updates the existing appointment and reserves/releases both slots in one transaction. The repository shares slot-release transactions with doctor schedule changes; F5 can extend the release path for waitlists. Keep the reschedule count on the appointment. | Both sides of 2 h and 24 h; third reschedule; third strike blocks; strike 31 days old ignored; block ends after 7 days |
| F4 | Patient | `DoctorSearchService` | Unrated doctors sort last on ties. F7 leave periods block overlapping slots so affected times are hidden from available choices. "Book earliest" calls F2's service; if the slot has just gone, say so. | Each filter; unapproved doctor hidden; no open slots hidden; tie broken by rating |
| F5 | Patient | `WaitlistEntry`, `WaitlistHoldWorker` | Slot becomes Held with `HeldUntil`. Accepting goes through F2's rules. The check at acceptance, not the worker, decides expiry. | First in line offered; accept at 14:59 and 15:01; passes on; empty list reopens the slot |
| F6 | Admin, Doctor | `CredentialService`, `LicenceExpiryWorker` | Allow only listed transitions; rejection needs a reason. Use the shared notifications to flag appointments. | Invalid transition; no reason; suspended doctor cannot publish; expiry day itself |
| F7 | Doctor, Patient, Admin | `DoctorLeavePeriod`, `DoctorLeaveCase`, `DoctorLeaveService`, `DoctorLeaveEscalationWorker` | Block open/held slots overlapping a custom leave period or remove a weekly template; track each affected booking independently; patients choose up to 3 nearest valid slots or cancel without a late-cancellation strike; unresolved cases escalate after 24 h. | Partial overlap; fewer than 3 alternatives; concurrent resolution; escalation boundary; patient not penalised |
| F8 | Doctor, Patient | built | Reference implementation. Keep its tests passing. | – |
| F9 | Doctor, Patient, staff | `LabOrder`, `ReportFile` | Check size, extension and file signature. Store in GridFS under a generated id, never in `wwwroot`; serve through an action that checks `IRecordAccessPolicy`. | Renamed `.exe`; oversized file; skipped step; another patient's file URL |
| F10 | Receptionist, Doctor, Patient | `QueueToken` | Unique token number per doctor per Dhaka day, from an atomic counter. Refresh the position with `fetch` polling. Patients see only their own details. | Simultaneous check-ins; emergency goes first; checked in twice; counter restarts next day |
| F11 | Receptionist, Doctor, System | `VisitStatusService`, `NoShowWorker` | One transition table and one method that changes status; route F2, F3 and F10 through it. Fill F8's `Encounter.AppointmentId`. | Every allowed and forbidden transition; grace boundary; checked-in patient never a no-show |
| F12 | Patient, Doctor | `AccessConsent`, `AccessLog` | Replace `DefaultRecordAccessPolicy` by implementing `IRecordAccessPolicy`. Log refused views too. Seed consent for the demo doctor. | Revoked mid-session; refused view logged; patient sees only their own log |
| F13 | Patient, Admin | `Feedback` | Unique index on appointment id. Recalculate the average when a review is hidden or restored. | Not Completed; second review; someone else's visit; last review hidden |
| F14 | Patient, System | `Reminder`, `ReminderWorker` | Uses F11 for Confirmed and `AppointmentRepository.CancelAndReleaseSlotAsync` for the slot. One reminder per appointment time. | Worker runs twice; rescheduled; confirmed at T-2h01m; booked less than 24 h ahead |
| F15 | Pharmacist, Admin | `Medicine`, `InventoryBatch` | Pharmacists manage only their own pharmacy's stock. Never let a quantity go below zero. | Expires today; duplicate batch; low-stock threshold; another pharmacy's batch |
| F16 | Patient, Doctor | `PharmacyMatchingService` | Compare required against available quantity per item; show a substitute separately from an exact match. | Full, partial and no stock; expired ignored; different strength not offered |
| F17 | Doctor, Patient | `Prescription`, `PrescriptionItem` | Created from an F8 `Encounter` by its treating doctor. Old versions stay read-only. Use a random verification code. The PDF needs a package (rule 4). | No items; quantity 0; another doctor's visit; edit keeps the old version |
| F18 | Doctor | `DrugInteraction`, `InteractionAlert` | Use `GetActiveAllergiesAsync`. Store each pair once, in a fixed order. Check on the server when saving; record who acknowledged. | Allergy match ignoring case; pair in either order; save without acknowledging; resolved allergy ignored |
| F19 | Pharmacist, Patient | `PharmacyOrder`, `OrderItem` | Deduct with conditional updates in one transaction. Only the latest prescription version can be filled. | Wrong code; order spans two batches; simultaneous fills; overfilling; rollback on failure |
| F20 | Admin | `AnalyticsService` | Aggregation in repositories. Group by Dhaka hours. Neutralise CSV cells starting with `= + - @`. | Empty range; end before start; no visits (no division by zero); both end dates included |

### F3 implementation policy

- A patient may cancel or reschedule their own active `Booked` or `Confirmed` appointment. A receptionist may do so for a patient. Doctors, admins and other roles cannot use these patient-side actions.
- The change cutoff is strict: at exactly 2 hours before the scheduled start, cancellation and rescheduling are refused. The repository repeats this check conditionally to prevent stale requests from bypassing it.
- A cancellation is **late** when it is made less than 24 hours before the appointment and more than 2 hours before it. Exactly 24 hours is not late; exactly 2 hours is already inside the prohibited window. A late cancellation adds one patient strike. Rescheduling does not add a strike.
- Every no-show adds one strike. The patient profile stores strike timestamps and prunes entries outside the rolling 30-day window atomically. The third strike applies `BlockedUntil = now + 7 days`; booking is allowed again at the exact `BlockedUntil` instant.
- An appointment may be rescheduled at most twice. The same appointment record is updated, preserving its identity and history count. The replacement slot is reserved, the appointment is updated, and the original slot is reopened in one MongoDB transaction. A failed step rolls back all three changes.
- A normal patient/receptionist cancellation marks the appointment `Cancelled`/inactive and reopens its slot in one transaction. Doctor schedule removal continues to use the existing Block/Delete slot-release modes and does not penalize the patient.
- Patient and doctor receive in-app cancellation/reschedule notices. Notification failures do not undo committed appointment changes. Booking restrictions are enforced by the existing F2 booking check and also apply to rescheduling.

### 5.6 Open questions – ask the team first

| Feature | Question |
|---|---|
| F3 | Resolved: cancellation less than 24 h before start, but more than 2 h before start, is late and adds one strike. |
| F3, F14 | Resolved with a default: an automatic cancellation for not confirming adds no strike. |
| F14 | Resolved: booked 3–24 h ahead, the reminder is sent straight away; booked less than 3 h ahead, the appointment is saved as Confirmed. |
| F11 | Which roles may make each remaining transition (cancellation and doctor-side status changes)? |
| F12 | Resolved: an appointment gives access automatically, the patient can revoke it at any time, and an emergency override needs a written reason and is always logged. |
| F9 | Resolved: receptionists collect samples and upload results; files up to 5 MB; stored in MongoDB (GridFS), because the team shares one database. |
| F10 | How is the estimated wait calculated? Who may mark an emergency? |
| F5 | Resolved with defaults: wait for one doctor on one fully booked day; a missed or declined offer leaves the line; patients who cannot book are skipped but keep their place; no offer unless the full 15 minutes end before the start; patients only. |
| F4 | Resolved with team defaults: patients only; maximum fee only (inclusive); date = one exact Dhaka day; a slot taken at booking is reported, never replaced; no demo ratings; specialty = the profile's free-text `Specialty`. |
| F18 | Built with a default, team to confirm: the doctor can acknowledge every severity; nothing is blocked outright. |
| F15 | Built with a default, team to confirm: the pharmacist sets it, per medicine in their own pharmacy; 20 units until then. |

### 5.7 Prompt to start an agent

```
Read README.md, especially section 5, then the F8 code as the example to follow.
Work on feature F__ only. Check that its dependencies are built, then give me a plan:
files, business rules, tests, and any questions from section 5.6.
Wait for my approval, then do one step of section 5.3 at a time, explaining each one.
```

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
  AvailabilityController.cs F1: weekly schedules, slot generation; F2: remove a day or a weekly schedule
  AppointmentController.cs  F2: choose patient / doctor / slot, book, my appointments, doctor schedule
  RecordAccessController.cs F12: consent page and access log (patient), emergency form (doctor)
  FeedbackController.cs     F13: review a visit, a doctor's reviews, admin moderation
  LabController.cs          F9: order tests, reception worklist, result files, review
  WaitlistController.cs     F5: join, place in line, accept / decline an offer
  DoctorSearchController.cs F4: filter doctors, earliest slot, "book earliest"
  MedicineController.cs, InventoryController.cs, PharmacistManagementController.cs   F15: catalog, stock, who works where
  PharmacyMatchingController.cs F16; PrescriptionController.cs F17 + F18; PharmacyOrderController.cs F19; AnalyticsController.cs F20
  DoctorManagementController.cs, NotificationController.cs
Models/                 M – MongoDB documents
  User.cs, Role.cs
  Encounter.cs, VitalSigns.cs        F8 visit record
  MedicalHistoryItem.cs              F8 allergy / chronic condition / surgery
  ClinicalCodes.cs                   ICD-10 validation shared by forms and services
  AvailabilityTemplate.cs, Slot.cs   F1 weekly schedule and bookable slot
  Appointment.cs, AppointmentStatus.cs  F2 booking (all F11 statuses defined)
  AccessConsent.cs, AccessLog.cs     F12 decision per patient and doctor; one entry per record view
  WaitlistEntry.cs                   F5 one patient waiting for one doctor on one day
  Feedback.cs                        F13 one review per completed appointment
  LabOrder.cs (+ ReportFile)         F9 one lab test or outside report
  Reminder.cs                        F14 one request to confirm per appointment start time
  DoctorSearch.cs                    F4 search criteria and results (not stored)
  Medicine, InventoryBatch, StockSetting, PharmacistProfile   F15
  Prescription.cs (+ PrescriptionItem)   F17 one version of a visit's prescription
  DrugInteraction.cs (+ InteractionAlert) F18
  PharmacyOrder.cs (+ OrderItem)     F19
  Hospital, Department, Pharmacy, DoctorProfile, PatientProfile, Notification
  ViewModels/                        LoginViewModel, HealthRecordViewModels, AvailabilityViewModels, AppointmentViewModels, ...
Views/                  V – Razor + Bootstrap, no business rules
  HealthRecord/Patients, Record, _HistorySection, Visit, VisitForm, HistoryForm
  Availability/Index, Form
  Appointment/ChoosePatient, Book, Slots, Mine, Schedule, _AppointmentTable
  Shared/_Layout, _StatusMessage, RecordProblem, Error
  Shared/Components/CancellationNotices   patient's "appointment cancelled" notice
ViewComponents/         CancellationNoticesViewComponent (unread cancellations, shown on every page to the patient)
Services/               M – business rules
  AuthService               login rules, lockout
  HealthRecordService       every F8 rule (24-hour edit window, validation, duplicates, timeline)
  RecordAccessPolicy        F12: decides who may see a record and logs every decision
  RecordAccessService       F12: grant, revoke, access log, emergency request
  AvailabilityService, AvailabilityManagementService   F1 rules
  AppointmentService        every F2 rule (open future slot, approved doctor, block, one per doctor per day, overlaps)
  BookingRules              F2 rules 2–5, shared by a normal booking and an accepted waitlist offer (F5)
  WaitlistService           every F5 rule (join, 15-minute hold, accept, pass on, reopen)
  FeedbackService           every F13 rule (who may review, moderation)
  LabService, ReportFileRules   F9 rules: steps and roles; accepted files
  ReminderService           every F14 rule (reminder, who must confirm, automatic cancellation); run by ReminderWorker
  DoctorSearchService       every F4 rule (filters, approved + open slot only, ranking, book earliest via F2)
  ScheduleChangeService     doctor removes a day / weekly schedule: close slots, cancel bookings, notify patients
  MedicineCatalogService, InventoryService   F15 rules
  MedicineSubstitution      the substitute rule, shared by F16 and F19
  PharmacyMatchingService   F16 ranking
  PrescriptionService       F17 rules, and F18's "acknowledge before saving"
  PrescriptionSafetyService F18 allergy and interaction check
  PharmacyOrderService      F19 rules
  AnalyticsService          F20 date range and rates
  ProfileService, AdminDoctorService, NotificationService
Repositories/           M – every MongoDB query (User, Encounter, MedicalHistory, Slot, Appointment, ...)
  AppointmentRepository     F2 booking transaction (slot Open → Booked + insert appointment) and cancel transaction
Data/
  MongoDbContext.cs         cluster client (Stable API, timeouts) + typed collections
  MongoConnectionCheck.cs   startup ping with clear error messages
  DbSeeder.cs               indexes + development demo data
  AppointmentIndexes.cs     names of the F2 unique indexes
  InventoryIndexes.cs, PrescriptionIndexes.cs   F15 and F17–F19 indexes
  PharmacySeeder.cs         F15 demo medicines and stock; InteractionSeeder.cs  F18 interaction table
Infrastructure/         ClinicTime (UTC ↔ Asia/Dhaka), ClaimsPrincipal → RecordActor,
                        PrescriptionPdf (F17), AnalyticsExport (F20 CSV and PDF), PdfDefaults (shared PDF fonts)
Settings/MongoDbSettings.cs
wwwroot/js/             app.js (theme, menu), login.js, health-record.js, appointments.js (F2 confirm / no double click),
                        doctor-search.js (F4: tidy filter URL, no double click)
```

Request flow (F8, saving a visit): `VisitForm.cshtml` → `HealthRecordController.NewVisit` (validates the
`EncounterFormViewModel`) → `HealthRecordService.CreateEncounterAsync` (role, access and clinical rules) →
`EncounterRepository.CreateAsync` → MongoDB `encounters` collection → redirect to `Visit`.

## F8 – Patient Health Record & Medical History

**Who can do what**

| Role | Can |
|---|---|
| Doctor | Search patients, open the records they have access to (F12), record visits, add allergies / chronic conditions / surgeries, edit their own entries within 24 h, mark entries resolved |
| Patient | View their own record only (read-only) |
| Receptionist, Pharmacist, Admin | No access to clinical records |

Which doctors may open a record is decided by F12 (`ConsentRecordAccessPolicy`), see its section below.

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

## F2 – Online Appointment Booking

**Status: complete.** Everything in F2's row and build notes is enforced in services, tested and verified:

- [x] Patients book an Open, future slot of an Approved doctor for themselves; Receptionists book for a patient they choose.
- [x] No double booking: slot Open → Booked and the appointment insert happen in one transaction, backed by two unique
      partial indexes. Simultaneous bookings of one slot: exactly one wins (repository test).
- [x] One active booking per patient, per doctor, per Asia/Dhaka day; no overlapping bookings; F3-blocked patients refused.
- [x] All F11 statuses defined; `status` and `isActive` always written together.
- [x] Slots booked by others are shown greyed out ("Booked" / "On hold"); the patient's own is marked "Your booking".
- [x] Doctors see their appointments (14 days) with each patient's name linking to the F8 health record.
- [x] Doctors can remove a day or a weekly schedule: bookings are cancelled with a reason in a transaction, and the patient
      sees a cancellation notice at their next login until dismissed.
- [x] Demo doctors Dr. Rafiq (Cardiology) and Dr. Mushfiq (Orthopedics) seeded with schedules (section 3).
- [x] Earlier F1 issues fixed: re-generating reports "already existed" instead of conflicts; overlap messages name the hospital;
      Receptionist/Pharmacist demo accounts seed correctly; `docker-compose.yml` runs a single-node replica set.
- [x] Automated tests: **433 passed, 0 failed** (16 transaction tests skip on a standalone MongoDB; on a replica set only the
      2 standalone-only tests skip). Build: 0 warnings, 0 errors.
- [x] End to end over HTTP on the Atlas cluster in throw-away databases: B1–B9 (50 checks) and B11–B16 (53 checks) passed.
- [ ] Not yet checked visually in a browser by the team (styling uses the existing classes; please look once).

**Who can do what**

| Role | Can |
|---|---|
| Patient | Choose an approved doctor, see their slots for the next 14 days (taken ones greyed out), book one for themselves, see their own appointments, and are told at login when a doctor cancelled one |
| Receptionist | Search for a patient, then do the same on that patient's behalf, and see that patient's appointments |
| Doctor | See their own appointments from today through the next 14 days (**Appointments** in the sidebar) with each patient's name linking to their health record; remove a day or a weekly schedule, which cancels the bookings in it |
| Pharmacist, Admin | No access |

**Business rules** (all in `AppointmentService`; rules 4 and 6 are also enforced by the database):
1. The slot must exist, be **Open** and start **after now**. A slot starting exactly now, or Held / Booked / Blocked, is refused.
2. The doctor must be an active user with an **Approved** profile.
3. A patient whose `PatientProfile.BlockedUntil` is after now cannot book (F3 will set it); the block ends exactly at that time.
4. At most **one active booking per patient, per doctor, per Asia/Dhaka day**: checked in the service and by the unique partial
   index `ux_appointments_patient_doctor_day` on `{patientId, doctorId, clinicDate}` where `isActive` is true.
5. A patient cannot hold two active bookings at **overlapping times**, with any doctor (team default for an open question).
6. **No double booking:** `AppointmentRepository.BookAsync` changes the slot Open → Booked with a conditional update and inserts
   the appointment in **one transaction**; if either fails, neither is saved. `ux_appointments_active_slot` is a second guard.
7. Patients book only for themselves; Receptionists for the patient they chose; other roles are refused.
8. After booking, the patient and the doctor get an in-app notification. A failed notification never undoes a booking.
9. All seven F11 statuses exist now (`Booked, Confirmed, CheckedIn, InConsultation, Completed, Cancelled, NoShow`).
   `isActive` is true for the first four; **F3 and F11 must update `status` and `isActive` together**.
10. **Taken slots are shown, not hidden.** The slot list shows a doctor's Open, Held and Booked slots; only Open ones have a
    button. Booked and Held slots are greyed out ("Booked", "On hold"), and the patient's own booking is marked "Your booking".
    Removed (Blocked) slots are not listed.
11. **Doctor sees who booked.** On **Appointments** the patient's name and a **Health record ›** button open
    `/HealthRecord/Record/{patientId}` (F8). The appointment gives the doctor access (F12), unless the patient revoked it.

**Removing a day or a schedule** (`ScheduleChangeService`, doctors only, own schedule only):
- **Remove day** (My availability → Upcoming days, or **Remove this day** on Appointments): every Open/Held slot that day is
  set to **Blocked** first, so nobody can book it meanwhile; then each active booking that day is cancelled and its slot
  blocked in **one transaction** (`AppointmentRepository.CancelAndReleaseSlotAsync`). The day shows as "Removed", and
  generating slots again does not reopen it (the blocked slots still exist). For today only slots that have not started yet
  are removed; a past day cannot be removed.
- **Remove** next to a weekly schedule deletes the template (so it is never regenerated), its future unbooked slots, and
  cancels its future bookings, deleting their slots. **Pause** still only stops generation and keeps existing slots and bookings.
- Each cancelled appointment gets `status = Cancelled`, `isActive = false`, `cancelledAt` and a `cancellationReason`
  ("Dr. Rafiq removed Tuesday, 15 Dec 2026 from their schedule."), shown under the status in the appointment lists.
- The patient gets an "Appointment cancelled" notification. **At their next login, and on every page until they dismiss it**,
  a yellow notice lists each cancellation with a **Book another time** link (`CancellationNoticesViewComponent` in
  `_Layout`). Dismissing marks the notification read. The patient may book the same doctor that day again (rule 4 only counts
  active bookings).

**MongoDB collection:** `appointments` (validator and indexes in `database/setup-database.js`, indexes also in `DbSeeder`).
Names are stored as a snapshot at booking time, like `Encounter.DoctorName` in F8.

**Request flow (booking):** `Slots.cshtml` → `AppointmentController.Book` (POST, antiforgery) → `AppointmentService.BookAsync`
(rules 1–5, 7) → `AppointmentRepository.BookAsync` (transaction, rule 6) → `NotificationService` → redirect to `Mine`.

**Tests:** `Services/AppointmentServiceTests` (every rule with its boundaries, slot availability), `Services/ScheduleChangeServiceTests`
(remove day / schedule, order of steps, past days, roles, notifications), `Controllers/AppointmentControllerTests` (roles,
antiforgery, redirects, 403/404), `Controllers/ScheduleChangeControllerTests` (remove actions, the cancellation notice),
`Repositories/AppointmentRepositoryTests` (transactions, simultaneous bookings, rollback, unique indexes, cancelling, blocking,
queries) and `Models/ModelTests` (`AppointmentTests`). The transaction tests need a replica set (see section 4).

### Test cases (manual)

| # | Steps | Expected |
|---|---|---|
| B1 | Start the app in Development; log in as doctor → My availability | Demo schedule listed; **Generate** again says "0 new … already existed" |
| B2 | Log in as patient → Book appointment → Dr. Demo Doctor → pick a slot → confirm | Redirected to My appointments with "Appointment booked…"; slot `Booked` in MongoDB; notification in the inbox; doctor sees it under Appointments |
| B3 | Book another slot with the same doctor on the same day | Back on the slot list: "Only one booking per doctor per day is allowed." |
| B4 | Two patients open the same doctor's slots in two browsers and book the same slot | One is booked; the other is told the slot is no longer available |
| B5 | Set `blockedUntil` on the patient's `patientProfiles` document to tomorrow, then book | Refused: "Booking is blocked until …" |
| B6 | Insert an Open slot that started an hour ago, then post its id | Not listed; posting it is refused: "This slot has already started." |
| B7 | Log in as receptionist → Book for a patient → search "demo" → Book › → pick a slot | Appointment saved with `bookedByRole = Receptionist`; listed as "Reception" |
| B8 | As doctor, pharmacist or admin open `/Appointment/Book`; as patient open `/Appointment/Schedule` | Access denied (sent to the login page) |
| B9 | As patient open `/Appointment/Mine?patientId=<another patient>` | 403 "You can only book and view your own appointments." |
| B10 | Run against a standalone local MongoDB and book | Refused with a message explaining that a replica set is needed |
| B11 | Patient A books a slot of Dr. Rafiq; patient B opens Dr. Rafiq's slots | That time is grey, "Booked", with no button; A sees it as "Your booking" |
| B12 | Log in as Dr. Rafiq → Appointments | Patient A's name is listed; it and **Health record ›** open A's health record |
| B13 | Dr. Rafiq → My availability → Upcoming days → **Remove day** on A's day | "Removed …: N open slot(s) closed, 1 booking(s) cancelled"; day marked Removed; its slots no longer offered |
| B14 | Log in as patient A | Yellow "One of your appointments has been cancelled" notice with Dr. Rafiq's reason; My appointments shows it Cancelled with the reason; **Dismiss** hides it |
| B15 | Patient B books Dr. Mushfiq; Dr. Mushfiq → **Remove** that weekly schedule | Template and its future slots gone; B's booking cancelled; B sees the notice at login |
| B16 | As patient, post to `/Availability/RemoveDay`; as Dr. Rafiq post Dr. Mushfiq's template id to `/Availability/Remove` | Sent to login (access denied); 404 |

B1–B9 were run over HTTP against the Atlas cluster in a throw-away database (50 checks passed), and B10 by the repository test.
B11–B16 were run the same way (53 checks passed).

**Assumptions to confirm with the team** (section 5.6):

| Question | What F2 does now |
|---|---|
| Can a patient hold overlapping bookings with different doctors? | No (rule 5) |
| How far ahead may patients book? | The 14 days F1 generates (`AppointmentService.BookingWindowDays`) |
| May a Receptionist book for any patient? | Yes: Receptionists are not linked to a hospital yet |
| Is the doctor notified of every booking? | Yes, in-app |
| Should only doctors a patient booked see their health record? | Yes, since F12: an appointment or the patient's consent is needed |
| When a doctor removes a day, are patients told by email/SMS too? | In-app notice only (F10 adds other channels) |

## F4 – Smart Doctor Search & Earliest-Slot Finder

**Status: implemented; pending browser check.** Every rule in F4's row and build notes is enforced in `DoctorSearchService`
and tested. Checked end to end over HTTP against a throw-away local database (S1–S12, 32 checks passed). Still to do by
the team: look at the page in a browser, and book successfully on a replica set (the local check server was standalone,
so S9 could only confirm the "needs a replica set" refusal).

**Depends on:** F1 (slots), F2 (`AppointmentService.BookAsync` does the actual booking, with every F2/F3 rule). Uses F6's
`verificationStatus` (already on `DoctorProfile`), F13's `ratingAverage` / `ratingCount` (0 until F13), and will use F7's leave.

**Who can do what**

| Role | Can |
|---|---|
| Patient | **Find a doctor** in the sidebar: filter, see each doctor's earliest open slot, book it in one click, or open all their times |
| Doctor, Receptionist, Pharmacist, Admin | No access (receptionists keep F2's **Book for a patient**) |

**Business rules** (all in `DoctorSearchService`):
1. Patients only.
2. Filters are optional and combined: **specialty** (exact, ignoring case), **hospital** (where the slot is: a doctor may
   work at several), **maximum fee** (inclusive; 0 allowed, negative refused) and **date** (one Asia/Dhaka day, from today to
   the end of the 14-day booking window; today is searched from now, the last day until the window ends). An unknown hospital
   or a date outside the window gives a message, not an error page.
3. Only doctors whose user account is active and whose profile is **Approved**, with at least one **Open** slot starting
   **after now** that matches the filters, are shown. Held, Booked and Blocked slots do not count. F7 blocks open slots overlapping doctor leave periods.
4. **Ranking:** earliest open slot first; on a tie, rated doctors before unrated ones (`ratingCount = 0`), higher average
   first; then name, so the order is stable.
5. **Book earliest** posts the slot the patient saw and calls F2's `BookAsync`, so the transaction, the F3 block, one booking
   per doctor per day and the overlap rule all apply. If the slot was taken or has started meanwhile, the patient is sent back
   to the same search with "That earliest slot was just taken…" and the refreshed list; a different time is never booked
   without asking. Other F2 refusals are shown as F2 words them.

**Queries** (no new collection or index; F4 only reads):
`DoctorProfileRepository.SearchApprovedAsync` (Approved, specialty with a case-insensitive collation, `fee ≤ max`),
`GetApprovedSpecialtiesAsync` (distinct), and `SlotRepository.GetEarliestOpenPerDoctorAsync` – one aggregation
`$match` (doctors, Open, range, hospital) → `$sort` by start → `$group` `$first` per doctor, using
`ix_slots_doctor_status_startUtc`.

**Request flow (search):** `DoctorSearch/Index.cshtml` (GET form, so a search can be bookmarked) →
`DoctorSearchController.Index` → `DoctorSearchService.SearchAsync` → the two repositories → ranked cards.
**Book earliest:** POST (antiforgery) → `DoctorSearchService.BookEarliestAsync` → `AppointmentService.BookAsync` →
redirect to **My appointments**, or back to the same search with the reason.

**Tests:** `Services/DoctorSearchServiceTests` (roles, each filter with its boundaries, Dhaka day vs UTC day, hidden doctors,
ranking and ties, book earliest), `Controllers/DoctorSearchControllerTests` (roles, antiforgery, mapping, redirects keep the
filters, 403), `Repositories/DoctorSearchRepositoryTests` (aggregation returns the earliest open slot per doctor, hospital and
range boundaries, Approved-only profile search, fee boundary, case-insensitive specialty).

### Test cases (manual)

| # | Steps | Expected |
|---|---|---|
| S1 | Log in as patient → **Find a doctor** | The three demo doctors, earliest slot first, each with **Book earliest** and **See all times** |
| S2 | Specialty **Cardiology** | Only Dr. Rafiq |
| S3 | Maximum fee **1200**; then **-5** | Dr. Mushfiq (৳1,200) and Demo Doctor (৳1,000), not Dr. Rafiq (৳1,500); then "Enter a maximum fee of 0 or more." |
| S4 | Date: yesterday; 15 days ahead; next Saturday | "cannot be in the past"; "up to 14 days ahead"; only Dr. Mushfiq, with a Saturday slot |
| S5 | Hospital: MediTrak Demo Hospital; then `/DoctorSearch?HospitalId=not-an-id` | All three; then "Choose a hospital from the list." |
| S6 | Specialty that no doctor has (edit the URL: `?Specialty=Dermatology`) | "No doctors with open slots match" with **Clear filters** |
| S7 | In MongoDB set Dr. Rafiq's `doctorProfiles.verificationStatus` to `Suspended`, reload | Dr. Rafiq is not listed (set it back to `Approved` afterwards) |
| S8 | Give two doctors slots at the same time and different `ratingAverage`/`ratingCount` | The higher-rated one is listed first; an unrated one last |
| S9 | **Book earliest** on a doctor, confirm | Booked: redirected to My appointments with "Appointment booked…" (on a standalone MongoDB: the replica-set message) |
| S10 | Open the results in two tabs; book a doctor's earliest slot in one, then **Book earliest** on the same doctor in the other | "That earliest slot was just taken…" and the list now shows the doctor's next slot |
| S11 | Post to `/DoctorSearch/BookEarliest` without the antiforgery token | 400 |
| S12 | As doctor, receptionist, admin or pharmacist open `/DoctorSearch` | Access denied; no **Find a doctor** link in their sidebar |

S1–S7 and S9–S12 were run over HTTP against a throw-away database on a local standalone MongoDB (32 checks passed); S8 is
covered by the service tests.

## F5 – Waitlist & Auto Slot Allocation

**Status: implemented; pending browser check.** Rules are in `WaitlistService`; F2's booking rules 2–5 moved unchanged from
`AppointmentService` to `BookingRules` so both use the same code. Needs a replica set, like F2.

**Business rules**
1. Patients only. A patient waits for **one doctor on one Asia/Dhaka day** in the 14-day window, only if that day still has
   slots but none is Open, and they have no active appointment with that doctor that day. One active entry per patient, doctor
   and day (unique partial index). A patient blocked by F3 cannot join.
2. When a patient or receptionist cancels or reschedules, the freed slot becomes **Held** instead of Open **in the same
   transaction** if someone is waiting, so nobody can book it in between.
3. It is offered to the first in line (earliest `joinedAt`) for **15 minutes**. Patients who cannot book it (blocked, overlapping
   visit, inactive account) are skipped but keep their place.
4. **Expiry is decided when accepting**: 14:59 works, exactly 15:00 is refused, whether or not the worker has run. Accepting
   applies F2's rules and does entry → Accepted, slot Held → Booked and the appointment insert in one transaction.
5. A declined or unanswered offer leaves the line (the patient may rejoin at the back) and the slot passes to the next patient.
6. With nobody left, or if the slot starts within 15 minutes, the slot reopens.
7. Doctor removes a day: its waitlist is closed and the patients are told. Doctor removes a weekly schedule: patients who were
   offered a deleted slot return to their place in line.

**`HeldUntil`** later than now = offered to one patient; now or earlier = waiting to be offered or passed on. Offers are a
compare-and-swap on this value, so two workers cannot offer one slot twice. `WaitlistHoldWorker` runs every 30 seconds, so an
unanswered slot passes on up to 30 seconds after the hold ends; it also recovers slots left Held if the app stopped.

**Flow:** `AppointmentService.CancelAsync` → `AppointmentRepository` (transaction: Held) → `WaitlistService.AllocateFreedSlotAsync`
→ `WaitlistRepository.OfferAsync` → notification → `WaitlistController.Accept` → `WaitlistRepository.AcceptAsync`.

**MongoDB collection:** `waitlistEntries`. Run `database/setup-database.js` again to add its validator; the app creates the indexes.

**Tests:** `Services/WaitlistServiceTests`, `Repositories/WaitlistRepositoryTests`, `Controllers/WaitlistControllerTests`.

### Test cases (manual)

| # | Steps | Expected |
|---|---|---|
| W1 | As a patient, open a doctor's slots on a day where every slot is taken by others | **Fully booked – join the waitlist** under that day; not shown on days with an open slot |
| W2 | Join; join again | Listed in **My waitlist** with place in line; second time "already on the waitlist" |
| W3 | Another patient cancels their booking that day | Slot "On hold" for others; first in line is notified and sees "A slot is held for you until …" |
| W4 | Accept within 15 minutes | Booked; listed in My appointments |
| W5 | Let 15 minutes pass, then accept | Refused as expired; the next patient gets the offer within about 30 seconds |
| W6 | Decline with nobody else waiting | The slot is open again |
| W7 | Post another patient's entry id to `/Waitlist/Accept` | 403 |
| W8 | As doctor, receptionist, pharmacist or admin open `/Waitlist` | Access denied; no **My waitlist** link |
| W9 | The doctor removes the day while patients wait | Entries Closed; patients get "Waitlist closed" |

## F10 – Queue & Token Management implementation notes

**Why F10 follows F2:** section 5.4 places F10 after F1 and F2 because tokens depend on booked appointments.
**Depends on:** F2 (`Appointment`, `AppointmentRepository`, `ClinicDate`, `AppointmentStatus.CheckedIn/InConsultation`). F11 will
later take over every status change, so keep F10's status writes in **one** repository method that F11 can replace.

**Rules (from the feature table and 5.5):** a token is issued at check-in; token numbers are unique per doctor per Asia/Dhaka
day and come from an atomic counter; patients see their live position and estimated wait; emergencies are served first;
patients see only their own details.

### Team defaults used for F10 (section 5.6)

| Question | Proposed default until answered |
|---|---|
| How is the estimated wait calculated? | People ahead × the doctor's slot length for that day (from the appointment's slot) |
| Who may mark an emergency? | Receptionist, at check-in or afterwards; Doctor may too |
| How early / late may a patient check in? | From 60 min before the start until the end of that clinic day |
| Walk-ins without an appointment? | Not in F10 (only booked appointments get tokens) |

### Implemented F10 components

1. **Model** – `Models/QueueToken.cs`: `Id, AppointmentId, DoctorId, DoctorName, PatientId, PatientName, HospitalId,
   ClinicDate ("yyyy-MM-dd", Dhaka), TokenNumber, IsEmergency, Status, CheckedInAt, CheckedInByUserId, CalledAt, CompletedAt`.
   `Models/QueueTokenStatus.cs`: `Waiting, Called, InConsultation, Done, Skipped`. Counter document
   `{ _id: "<doctorId>|<clinicDate>", seq }` in a `queueCounters` collection. Add both collection names to
   `MongoDbSettings`, properties to `MongoDbContext`, validators to `database/setup-database.js`.
   Indexes (`Data/QueueIndexes.cs`, created in `DbSeeder` and the setup script): unique `{doctorId, clinicDate, tokenNumber}`,
   unique `{appointmentId}` (checked in twice → refused), and `{doctorId, clinicDate, status}` for the queue query.
2. **Repository** – `IQueueRepository` / `QueueRepository`:
   - `NextTokenNumberAsync(doctorId, clinicDate)` – `FindOneAndUpdate` with `$inc`, `IsUpsert = true`,
     `ReturnDocument.After`. A new day has a new `_id`, so the counter restarts at 1 by itself.
   - `CheckInAsync(token, appointment, now)` – in a transaction like `AppointmentRepository.BookAsync`: conditional update
     of the appointment (`Id`, `IsActive`, status in `Booked/Confirmed` → `CheckedIn`), then insert the token; map
     duplicate-key on `{appointmentId}` to `AlreadyCheckedIn`; standalone server → `TransactionsUnsupported`.
   - `GetQueueAsync(doctorId, clinicDate)`, `GetForPatientTodayAsync(patientId, clinicDate)`, `SetEmergencyAsync`,
     `CallNextAsync` (conditional Waiting → Called, then appointment → `InConsultation`), `CompleteAsync`.
3. **Service** – `IQueueService` / `QueueService` (all rules, returns a result object like `AppointmentResult<T>`):
   - Check-in: Receptionist only; appointment exists, is active, is **today** in Dhaka, inside the check-in window.
   - Order: emergencies first (by check-in time), then by token number. Position = waiting tokens ahead of yours.
   - Estimated wait per the default above; never negative; 0 when you are next.
   - Patient view returns only the caller's own token (no other names); Doctor sees only their own queue.
   - Notify the patient ("Checked in – token N") and, when called, ("Please go to Dr. X") via `INotificationService`.
4. **Service tests** (`tests/MediTrak.Tests/Services/QueueServiceTests.cs`): check-in of a tomorrow / cancelled / other-doctor
   appointment refused; window boundaries (60 min before exactly, 61 min before); emergency jumps the queue; two
   emergencies keep check-in order; position and wait for first, middle and last; patient cannot read another's token;
   wrong roles refused.
5. **Repository tests** (real MongoDB, `[Collection("mongo")]`): 20 simultaneous `NextTokenNumberAsync` calls give 1…20
   with no gaps or duplicates; counter restarts on the next clinic day; checking in twice → `AlreadyCheckedIn`; rollback
   leaves the appointment `Booked` when the insert fails; standalone → `TransactionsUnsupported` (use `RequireTransactions()`).
6. **Controller + ViewModels** – `QueueController`: `CheckIn` (Receptionist: pick doctor → today's appointments → Check in,
   antiforgery), `Doctor` (today's queue, Call next / Complete / Emergency), `Mine` (patient's token, position, wait) and
   `Status` (JSON for polling: only the caller's own data). Controller tests for roles, antiforgery attributes, another
   patient's id, 403/404 via `RecordProblem`.
7. **Views + JS** – `Views/Queue/CheckIn, Doctor, Mine` using `page-heading`, `dashboard-card`, `section-heading`,
   `count-pill`, `status-pill`, `availability-table`, `empty-state`. `wwwroot/js/queue.js`: `fetch('/Queue/Status')` every
   15 s to refresh position/wait (the server stays the source of truth). Sidebar links in `_Layout` per role; a "Today's
   token" panel on the patient dashboard.
8. **Register + seed** – `IQueueRepository`, `IQueueService` as `Scoped` in `Program.cs`; nothing extra to seed (book with
   the demo doctors, then check in as receptionist@meditrack.local).
9. **Watch out:** `ScheduleChangeService.RemoveDayAsync` cancels every *active* appointment later today – once F10 exists,
   skip appointments already `CheckedIn`/`InConsultation` (or ask the team), and add a test for it.
10. **Verify + document** – build with 0 warnings, run all tests on a standalone server and a replica set (section 4), and
    complete the browser checks Q1–Q12 below as Receptionist, Doctor and Patient. Only after those checks pass, set F10's
    Status to **Done**. A suitable commit message is `F10: issue queue tokens at check-in with atomic per-day counter`.

### F10 manual verification (Q1–Q12)

After applying the F10 patch, verify these in the browser against a MongoDB replica set (transactions are required):

| ID | Role | Action | Expected result |
|---|---|---|---|
| Q1 | Receptionist | Open Queue check-in and select a doctor with an appointment today. | Only that doctor's eligible booked/confirmed appointments appear. |
| Q2 | Receptionist | Try to check in an appointment more than 60 minutes before its start. | Check-in is refused and no token is issued. |
| Q3 | Receptionist | Check in exactly 60 minutes before the appointment. | Appointment becomes CheckedIn and a token is issued. |
| Q4 | Receptionist | Check in the same appointment again. | The second attempt is refused; the original token remains. |
| Q5 | Receptionist | Check in two patients for one doctor. | Each receives a different token number, starting from 1 for that doctor and Dhaka day. |
| Q6 | Receptionist | Mark a waiting token as emergency after check-in. | It moves ahead of regular waiting tokens. |
| Q7 | Doctor | Open Today's queue and choose Call next. | The earliest emergency is called first; emergency ties use check-in order. |
| Q8 | Doctor | Complete the called patient. | Token becomes Done and appointment becomes Completed/inactive. |
| Q9 | Patient | Open Today's queue token. | The patient sees only their own token, people ahead and estimated wait. |
| Q10 | Patient | Keep the token page open while the doctor calls the next patient. | Status/position refreshes automatically (15-second polling). |
| Q11 | Doctor | Open another doctor's queue URL. | Access is refused; a doctor sees only their own queue. |
| Q12 | Doctor | Remove a day containing CheckedIn/InConsultation appointments. | In-progress appointments are not cancelled by schedule removal. |

**F10 defaults:** check-in opens exactly 60 minutes before the appointment and remains available until the end of that Dhaka clinic day; walk-ins are not included. Estimated wait is the number of waiting patients ahead multiplied by the checked-in appointment's slot duration. The next patient has position and estimated wait of zero. Receptionists can set emergency priority at check-in or from the check-in queue; doctors can change it while the patient is waiting.

## F12 – Record Access Consent & Audit Log

**Who may open a record** (`ConsentRecordAccessPolicy`, checked on every request, first match wins):

1. The patient, their own record only. Receptionists, pharmacists and admins never.
2. A doctor the patient **granted** access.
3. A doctor with an **appointment** that was not cancelled or missed (completed ones count), if the patient has not decided about them.
4. A doctor who requested **emergency access** in the last hour, even after a revocation. Revoking again ends it.

A revocation stays until the patient grants access again; a new appointment does not undo it. It also stops the treating doctor
from editing the visit or its prescription.

**Emergency access** needs an active, Approved doctor and a reason of 10–500 characters. The patient is notified.

**The log** (`accessLogs`) gets one entry per request for each record opened or refused. If the entry cannot be saved, the
record is not shown. The app has no way to change or delete entries. Patients see entries by everybody else; their own views are
stored but not listed, and another patient who tried a link is not named. A pharmacist filling a prescription with the
patient's code (F19) is not a record view and is not logged here.

**Walk-in patients** without an appointment must grant access first, or the doctor uses the emergency form.

### Test cases (manual)

| ID | Role | Action | Expected result |
|---|---|---|---|
| A1 | doctor@ | Open the demo patient's record | Opens: consent is seeded |
| A2 | rafiq@ (no appointment) | Open the same record | 403 with "Request emergency access" |
| A3 | Patient | Open **Record access** | A1 is "Allowed", A2 is "Refused" in the log |
| A4 | Patient | Give Dr. Rafiq access, then remove it while his page is open | He can open the record; his next click is refused |
| A5 | rafiq@ | Request emergency access with the reason "short", then with a full reason | Refused; then the record opens for 1 hour |
| A6 | Patient | Check notifications and the log | Notified; the log shows the reason |
| A7 | Patient | Book an appointment with Dr. Mushfiq | He can open the record; after cancelling he cannot |
| A8 | Doctor, Admin | Open `/RecordAccess` | Access denied |

## F9 – Lab Test Ordering & Result Review

**Status: implemented; pending browser check.** Rules are in `LabService`; accepted files are in `ReportFileRules`.

**Steps:** Ordered → Sample collected → Result uploaded → Reviewed. No step can be skipped, repeated or undone; the database checks this too.

| Who | May |
|---|---|
| Treating doctor of the visit | Order tests (each test once per visit) and review their results |
| Receptionist | See the worklist, mark the sample as collected, upload the result. They cannot open a result |
| Patient | See their own tests and results, also before review; upload a report from outside the clinic for a doctor who has access to their record |
| Other doctors with access (F12) | Open results, but not review them |

An outside report starts at "Result uploaded" and is reviewed by the doctor the patient chose. If the patient removes a doctor's access, that
doctor can no longer open or review the results. Every view by a doctor or patient is in the F12 access log as "Lab results".

**Files:** PDF, JPG or PNG, up to 5 MB. The extension must match the first bytes of the file, so a renamed `.exe` is refused. The files are in
MongoDB GridFS (bucket `labReports`), not in a folder, so every computer that uses the shared database can open them. They count towards its
storage quota. `/Lab/Report/{id}` is the only way to a file, and it is always sent as a download. Files are not scanned for viruses.

**A file cannot be replaced after uploading.** The upload page shows the patient and test and warns about this.

**MongoDB collections:** `labOrders`, `labReports.files`, `labReports.chunks`. Run `database/setup-database.js` again: it adds the validator and
allows the new access log entry. If the older validators are installed and this is skipped, lab pages fail because their log entry is refused.

**Tests:** `Services/LabServiceTests`, `Services/ReportFileRulesTests`, `Repositories/LabOrderRepositoryTests`, `Controllers/LabControllerTests`.

### Test cases (manual)

| ID | Role | Action | Expected result |
|---|---|---|---|
| L1 | Doctor | Open an own visit, **Lab tests**, order "Complete blood count"; order it again | Ordered; then "already ordered for this visit" |
| L2 | Receptionist | **Lab worklist**: mark the sample as collected, upload a PDF | Moves to "Sample collected", then leaves the worklist; the doctor and the patient are notified |
| L3 | Receptionist | Upload a renamed `.exe`, an empty file and a file over 5 MB | Each refused with the reason |
| L4 | Patient | Open **My lab results** before the review | Can download it; the page says it is not reviewed yet |
| L5 | Doctor | **Results to review**: open it, add a comment, mark as reviewed | Reviewed; the patient is notified and sees the comment |
| L6 | Patient | **Upload an outside report** and choose a doctor | That doctor finds it under **Results to review** |
| L7 | Patient | Remove the doctor's access, then the doctor opens the result | 403; shown as "Refused" in the access log |
| L8 | Another patient, receptionist | Open `/Lab/Report/{id}` of that result | Refused |

## F13 – Patient Feedback & Ratings

**Status: implemented; pending browser check.** Rules are in `FeedbackService`.

1. Only the patient of a **Completed** appointment can review it, once: 1 to 5 stars and an optional comment. A review cannot be edited.
2. A review counts and is visible straight away. Patients, doctors and admins can read it.
3. Doctors and other patients do not see who wrote it. Admins do.
4. An admin can **hide** a review with a written reason and **restore** it. The patient is told both times. A hidden review does not count.
5. The doctor's `ratingAverage` and `ratingCount` (used by F4) are recalculated from the visible reviews in the same transaction as every new,
   hidden or restored review. If the last review is hidden, the doctor is unrated again.

Reviewing needs MongoDB transactions, so a **replica set** (section 2).

**MongoDB collection:** `feedback`. Run `database/setup-database.js` again to add its validator; the app creates the indexes.

**Tests:** `Services/FeedbackServiceTests`, `Repositories/FeedbackRepositoryTests`, `Controllers/FeedbackControllerTests`.

### Test cases (manual)

| ID | Role | Action | Expected result |
|---|---|---|---|
| R1 | Patient | Open **My appointments** after a visit was completed (F10), choose **Review visit** | Form for that visit; other visits have no such button |
| R2 | Patient | Send 4 stars with a comment, then open the same link again | "Your rating ★★★★☆" in the list; then "already reviewed" |
| R3 | Another patient | Open **Find a doctor** and the doctor's rating | The review without a name |
| R4 | Doctor | Open **My reviews** | The review without a name |
| R5 | Admin | **Moderate reviews**: hide it with a reason | Moves to **Hidden**; the doctor's rating changes; the patient is told the reason |
| R6 | Admin | Restore it | Visible and counted again |
| R7 | Patient | Open the review link of another patient's visit, or of one that is not completed | Refused |

## F14 – Appointment Confirmation & Reminders

**Status: implemented; pending browser check.** The rules and time limits are in `ReminderService`; `ReminderWorker` runs them every minute.

1. An appointment booked for, or moved to, less than 3 hours ahead is saved as **Confirmed**. Any other is **Booked** and the patient must confirm it.
2. From 24 hours before the start, a Booked appointment gets one in-app reminder. Booked less than 24 hours ahead, it is reminded within a minute.
   No reminder is sent later than 2 h 50 min before the start, so the patient always has at least 50 minutes to answer.
3. A reminded appointment that is still Booked 2 hours before the start is cancelled. This adds **no strike**. Its slot is offered to the waitlist
   (F5) or reopens. The patient and the doctor are notified.
4. An appointment that was never reminded (for example, the app was not running) is never cancelled automatically; the patient can still confirm it.
5. Rescheduling, also after a doctor's leave (F7), asks for a new confirmation: the old reminder is closed and the new time gets its own.
6. While the patient still has to choose an alternative for a doctor's leave, there is no reminder and no automatic cancellation.
7. Confirming, cancelling or moving the appointment closes the reminder and marks its message as read on the next pass.

**Running twice is safe:** a unique index on appointment + start time lets one worker claim a reminder. A claim that was not sent is retried
after 5 minutes. The cancellation only succeeds while the appointment is still Booked at the same time, so a patient who confirms at that moment keeps it.

**MongoDB collection:** `reminders`. Run `database/setup-database.js` again to add its validator; the app creates the indexes.

**Tests:** `Services/ReminderServiceTests`, `Repositories/ReminderRepositoryTests`.

### Test cases (manual)

| ID | Role | Action | Expected result |
|---|---|---|---|
| N1 | Patient | Book a slot 3–24 hours ahead, wait a minute | "Please confirm your appointment" in the inbox, once; **My appointments** shows the time to confirm by |
| N2 | Patient | Choose **Confirm visit**, wait a minute | Confirmed; the reminder is marked read |
| N3 | Patient | Book a slot less than 3 hours ahead | Confirmed straight away; no reminder |
| N4 | Patient | Leave a reminded appointment unconfirmed until 2 hours before the start | Cancelled; notice after login; no booking strike; the doctor is notified |
| N5 | Another patient | Be on the waitlist for the doctor and day of N4 | Gets the 15-minute offer |
| N6 | Patient | Reschedule a confirmed appointment to another time 3–24 hours ahead | Booked again; a new reminder for the new time |

## F15–F20 – Prescription & Pharmacy (Module 3)

Flow: a doctor writes a prescription from an F8 visit (F17) → the server checks allergies and interactions (F18) → the patient
finds a pharmacy (F16) → a pharmacist enters the code and fills it from stock (F15, F19) → admins see the totals (F20).
Editing a prescription (F17), filling and cancelling an order (F19) use transactions, so they need a **replica set** (section 2).

### Defaults used where the plan was silent (team to confirm)

| Feature | Default | Where |
|---|---|---|
| F15 | Low-stock limit 20 until a pharmacist sets one; a notification goes out when a change crosses the limit | `InventoryService.DefaultLowStockThreshold` |
| F15 | A batch expires **on** its expiry date (Dhaka) | `InventoryBatch.IsExpired` |
| F15 | Pharmacists and admins add medicines; only admins edit or discontinue them; admins assign each pharmacist to a pharmacy | `MedicineCatalogService`, `InventoryService` |
| F16 | A pharmacy's share is the average over the medicines, so each medicine counts equally | `PharmacyMatchingService` |
| F16, F19 | A substitute needs the same generic name, strength **and form**, and is offered only when the prescribed brand has no usable stock | `MedicineSubstitution` |
| F17 | One prescription per visit; at most 20 medicines, 365 days and 1000 units each; no edits once any unit is dispensed | `PrescriptionService` |
| F18 | Allergies are compared with the generic name, brand and drug group of a medicine; every severity can be acknowledged | `PrescriptionSafetyService` |
| F18 | The interaction table is a **small sample for this project, not a clinically reviewed list** | `InteractionSeeder` |
| F19 | Order status: Preparing → Ready → Collected; cancelling before collection returns the units to their batches | `PharmacyOrder.CanMove` |
| F20 | No-show rate = no-shows ÷ (completed + no-shows); other appointment figures leave out cancelled ones; top 10 medicines by number of prescriptions | `AnalyticsService` |

### Test cases (manual)

| ID | Role | Action | Expected result |
|---|---|---|---|
| M1 | Pharmacist | Open **Pharmacy stock** | Seclo first with "Low stock"; its expired batch SEC-OLD cannot be dispensed |
| M2 | Pharmacist | Dispense more than a batch holds | Refused with the number left; stock unchanged |
| M3 | Pharmacist | Add a batch number that already exists for the medicine, then one with a past expiry date | Both refused with the reason |
| M4 | Admin | Open **Pharmacists**, then **Medicine catalog** | Can assign a pharmacy; can edit and discontinue medicines |
| M5 | Doctor | Record a visit for the demo patient → **Prescription** → Moxacil → save | Severe penicillin alert; not saved until it is ticked |
| M6 | Doctor | Prescribe Warin and Inflam together, in either order | Severe interaction alert |
| M7 | Doctor | Save with no medicine, then with quantity 0 | Refused both times |
| M8 | Doctor | Edit the prescription | Version 2 with a new code; version 1 stays readable and cannot be edited |
| M9 | Another doctor (rafiq@) | Open **Prescription** on that visit and try `/Prescription/Edit/{id}` | Can read it, cannot edit it |
| M10 | Patient | **My prescriptions** → open → **Download PDF** | PDF with the medicines and the verification code |
| M11 | Patient | **Find a pharmacy** for Ace 50 and Seclo 20 | Gulshan 100 %; Demo Pharmacy 80 % with Napa marked as a substitute and only 12 Seclo |
| M12 | Pharmacist | **Fill prescriptions** with a wrong code, then with the code of version 1 | "No prescription has this code"; "The doctor replaced this prescription" |
| M13 | Pharmacist | Fill M11's prescription with the correct code | 40 Napa from NAP-001 and 10 from NAP-002 (earliest expiry first); prescription partly filled |
| M14 | pharmacist2@ | Enter the same code | Only 8 Seclo are still open |
| M15 | Pharmacist | Mark the order ready; patient opens **Pharmacy orders** | Status Ready, and a notification |
| M16 | Pharmacist | Cancel the order | The units are back in the same batches and can be filled again |
| M17 | Admin | **Reports** with the end before the start; then a range without data | Refused with the reason; "No finished visits" instead of a rate |
| M18 | Admin | Download CSV and PDF | Same figures as the page |
| M19 | Any other role | Open `/Inventory`, `/PharmacyOrder`, `/Analytics` | Access denied; no link in the sidebar |

## Third-party packages
| Package | Purpose |
|---|---|
| MongoDB.Driver | MongoDB access from C# |
| QuestPDF (Community licence) | Draws the F17 prescription PDF and the F20 report PDF |
| xunit.v3, NSubstitute (tests only) | Unit tests and test doubles |
| Bootstrap 5.3 (CDN) | Layout and form styling |


### F6 — Doctor Credential Verification

- Newly registered doctor accounts are created with a `Pending` credential status; existing development demo doctors remain Approved for compatibility.
- Administrators can review doctor profiles and approve, reject, or suspend credentials. Rejection and suspension require a reason, and every decision is recorded with the reviewing administrator and UTC timestamp.
- A licence expiry date is recorded at registration. Expired Approved profiles are conditionally changed to Suspended by a hosted worker.
- Future active Booked/Confirmed appointments are flagged in MongoDB and patients receive an in-app notification asking them to contact the clinic.
- Appointment search, booking, waitlist acceptance, and slot generation continue to require an Approved doctor profile.
- The application does not perform a live BMDC/medical-board lookup; the administrator is responsible for checking the submitted licence details against the issuing authority before approving.


### F7 — Doctor Leave & Bulk Rescheduling

- Doctors can report a full clinic day, a custom date/time period (including partial-day leave), or remove a weekly schedule as leave. Open and held slots overlapping a leave period are blocked; booked slots remain linked to their appointments until the patient decides.
- Each future Booked/Confirmed appointment overlapping the leave receives one `DoctorLeaveCase`, with a 24-hour deadline and up to three nearest open slots for the same doctor. Suggestions exclude slots that conflict with the patient's other active appointments.
- Patients can accept a suggested alternative (the existing transactional F3 reschedule path is reused, with the doctor-leave time-cutoff exception); the original leave slot remains Blocked. They can instead cancel the affected appointment without a late-cancellation strike.
- `DoctorLeaveEscalationWorker` checks every minute and conditionally escalates unresolved cases at the 24-hour deadline, notifying active Admin accounts. Administrators can review the escalation list from the sidebar.
- Leave periods are persisted so later slot generation cannot publish slots inside a reported absence. Leave cases are idempotent per appointment/start time and indexed by appointment, patient/status, and status/deadline.

**Manual F7 verification:** report a future partial-day leave that overlaps one slot; verify that an overlapping open slot is blocked and a booked patient receives the leave notice; confirm that the patient sees up to three valid nearby alternatives; choose one and verify the appointment and both slots update; repeat and cancel instead, verifying no F3 strike; leave a case untouched for 24 hours and verify it appears in Admin → Leave escalations and an Admin notification is created. Also test a day leave and a weekly-template leave, and confirm CheckedIn/InConsultation appointments are not included.
