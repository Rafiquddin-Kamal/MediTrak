# MediTrak – ASP.NET Core MVC + MongoDB

Hospital & Doctor Appointment Management (CSE470). Patients find and book doctors, doctors record visits and
prescribe, and pharmacists fill the prescriptions, across a small network of hospitals.

**Contents:** [The 20 features](#the-20-features) · [1. Install the dependencies](#1-install-the-dependencies)
([Windows](#windows) · [macOS](#macos)) · [2. Connect to MongoDB](#2-connect-to-the-mongodb-cluster) · [3. Run](#3-run) ·
[4. Tests](#4-unit-tests) · [5. Instructions for AI agents](#5-instructions-for-ai-agents) ·
[Project structure](#folder-structure-and-mvc-mapping) · [F8 reference](#f8--patient-health-record--medical-history)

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
- [x] Automated tests: 243 passed, 0 failed, 0 errors.


### Registration – Manual verification

- [x] Registration page opens successfully.
- [x] New Patient account can be registered.
- [x] Newly registered Patient can log in.
- [x] Application builds successfully.
- [x] Automated tests: 243 passed, 0 failed.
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
| F1 | Doctor Availability Scheduling | Weekly templates (day, hours, slot length, breaks) per hospital generate bookable slots; overlapping times across hospitals are rejected. | 1 | Not started |
| F2 | Online Appointment Booking | Slot reserved in a transaction, so no double booking; at most one active booking per patient per doctor per day; patients blocked by F3 cannot book. | 1 | Not started |
| F3 | Cancellation, Rescheduling & No-Show Policy | No changes within 2 h of the start; at most 2 reschedules; a freed slot goes to the waitlist (F5); 3 no-shows or late cancellations in 30 days block booking for 7 days. | 2 | Not started |
| F4 | Smart Doctor Search & Earliest-Slot Finder | Filter by specialty, hospital, fee and date; show only verified doctors who are not on leave and have open slots; rank by earliest slot, then rating; one-click "book earliest available". | 2 | Not started |
| F5 | Waitlist & Auto Slot Allocation | A freed slot is offered to the first in line with a 15-minute hold, then passes to the next; accepting books the slot. | 3 | Not started |
| F6 | Doctor Credential Verification | Pending → Approved / Rejected (with reason) / Suspended; only Approved doctors can publish slots; an expired licence auto-suspends the doctor and flags upcoming appointments. | 3 | Not started |
| F7 | Doctor Leave & Bulk Rescheduling | Leave flags affected appointments, notifies patients, and offers the 3 nearest alternatives or cancellation; unresolved after 24 h → escalated to Admin. | 4 | Not started |

### Module 2 – Visit & Clinical (Member 2)
| ID | Feature | Rules / acceptance criteria | Sprint | Status |
|---|---|---|---|---|
| F8 | Patient Health Record & Medical History | Per-visit notes, vitals and ICD-10 diagnosis; allergies, conditions and surgeries as a timeline; only the treating doctor can edit, only within 24 h. Allergy data feeds F18. | 1 | **Done** |
| F9 | Lab Test Ordering & Result Review | Ordered → Sample Collected → Result Uploaded → Reviewed; PDF/image upload with type and size validation; outside reports uploaded by patients go to doctor review; access checked by F12. | 3 | Not started |
| F10 | Queue & Token Management | Token at check-in; live queue position and estimated wait; emergency priority. | 1 | Not started |
| F11 | Visit Status Tracking | Booked → Confirmed → Checked-in → In Consultation → Completed / Cancelled / No-show; invalid transitions rejected; automatic no-show after a grace period. | 2 | Not started |
| F12 | Record Access Consent & Audit Log | Patient grants or revokes a doctor's access; every record view is checked and logged; the patient sees the log. | 2 | Not started |
| F13 | Patient Feedback & Ratings | Only after a Completed visit; one review per visit; admin moderation; doctor's average rating recalculated. | 4 | Not started |
| F14 | Appointment Confirmation & Reminders | A 24 h reminder asks the patient to confirm; unconfirmed 2 h before the start → auto-cancel and slot to waitlist (F5); reminders cancelled when the appointment changes; in-app inbox. | 3 | Not started |

### Module 3 – Prescription & Pharmacy (Member 3)
| ID | Feature | Rules / acceptance criteria | Sprint | Status |
|---|---|---|---|---|
| F15 | Medicine Catalog & Pharmacy Inventory | Generic, brand, strength, form; stock by batch with expiry; low-stock alerts; expired batches cannot be dispensed. | 1 | Not started |
| F16 | Prescription-Based Pharmacy Matching | Rank pharmacies by the share of a prescription they can fill from non-expired stock; suggest a same-generic, same-strength substitute when a brand is out of stock. | 2 | Not started |
| F17 | E-Prescription Management | Created from a visit (dosage, frequency, duration, quantity); PDF with a verification code; edits create a new version. | 1 | Not started |
| F18 | Drug Interaction & Allergy Alerts | Check against patient allergies (F8) and an interaction table; severity-based alert the doctor must acknowledge before saving. | 2 | Not started |
| F19 | Prescription Fulfilment & Pharmacy Orders | Pharmacist verifies the code; partial fills allowed; stock deducted earliest-expiry-first in one transaction; order status tracked. | 3 | Not started |
| F20 | Hospital Analytics & Reports | No-show rate, appointments by department, peak hours and top medicines for a date range; CSV/PDF export. | 4 | Not started |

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
This is enough for what is built so far. Features with transactions (F2, F5, F7, F19) need a **replica set**. Atlas
already is one; a default local server or the Docker container is not.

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
| Patient | patient@meditrack.local | Patient@12345 |

The demo patient starts with a severe penicillin allergy and type 2 diabetes in their history.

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
| Sprint 1 | F1 → F2 → F10; F15 → F17 (F8 is done) | Booking needs slots; tokens need appointments; prescriptions need medicines |
| Sprint 2 | F11 → F3 → F4; F12; F18 → F16 | F3 needs F11's no-show status |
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
| F3 | Patient, Receptionist | `CancellationService` | Reschedule = book the new slot and free the old in one transaction. Release slots through one shared `ISlotReleaseService`, which F5 extends. Keep a count on the appointment. | Both sides of 2 h; third reschedule; third strike blocks; strike 31 days old ignored; block ends after 7 days |
| F4 | Patient | `DoctorSearchService` | Unrated doctors sort last on ties. Leave has no effect until F7. "Book earliest" calls F2's service; if the slot has just gone, say so. | Each filter; unapproved doctor hidden; no open slots hidden; tie broken by rating |
| F5 | Patient | `WaitlistEntry`, `WaitlistHoldWorker` | Slot becomes Held with `HeldUntil`. Accepting goes through F2's rules. The check at acceptance, not the worker, decides expiry. | First in line offered; accept at 14:59 and 15:01; passes on; empty list reopens the slot |
| F6 | Admin, Doctor | `CredentialService`, `LicenceExpiryWorker` | Allow only listed transitions; rejection needs a reason. Use the shared notifications to flag appointments. | Invalid transition; no reason; suspended doctor cannot publish; expiry day itself |
| F7 | Doctor, Patient, Admin | `LeaveRequest`, `LeaveService` | Block open slots in the leave period. Reuse F3's reschedule and F14's notifications. Track each appointment's resolution. | Partial overlap; fewer than 3 alternatives; escalation after 24 h; patient not penalised |
| F8 | Doctor, Patient | built | Reference implementation. Keep its tests passing. | – |
| F9 | Doctor, Patient, staff | `LabOrder`, `ReportFile` | Check size, extension and file signature. Store outside `wwwroot` under a generated name; serve through an action that checks `IRecordAccessPolicy`. | Renamed `.exe`; oversized file; skipped step; another patient's file URL |
| F10 | Receptionist, Doctor, Patient | `QueueToken` | Unique token number per doctor per Dhaka day, from an atomic counter. Refresh the position with `fetch` polling. Patients see only their own details. | Simultaneous check-ins; emergency goes first; checked in twice; counter restarts next day |
| F11 | Receptionist, Doctor, System | `VisitStatusService`, `NoShowWorker` | One transition table and one method that changes status; route F2, F3 and F10 through it. Fill F8's `Encounter.AppointmentId`. | Every allowed and forbidden transition; grace boundary; checked-in patient never a no-show |
| F12 | Patient, Doctor | `AccessConsent`, `AccessLog` | Replace `DefaultRecordAccessPolicy` by implementing `IRecordAccessPolicy`. Log refused views too. Seed consent for the demo doctor. | Revoked mid-session; refused view logged; patient sees only their own log |
| F13 | Patient, Admin | `Feedback` | Unique index on appointment id. Recalculate the average when a review is hidden or restored. | Not Completed; second review; someone else's visit; last review hidden |
| F14 | Patient, System | `Reminder`, `ReminderWorker` | Uses F11 for Confirmed/Cancelled and `ISlotReleaseService` for the slot. One reminder per appointment time. | Worker runs twice; rescheduled; confirmed at T-2h01m; booked less than 24 h ahead |
| F15 | Pharmacist, Admin | `Medicine`, `InventoryBatch` | Pharmacists manage only their own pharmacy's stock. Never let a quantity go below zero. | Expires today; duplicate batch; low-stock threshold; another pharmacy's batch |
| F16 | Patient, Doctor | `PharmacyMatchingService` | Compare required against available quantity per item; show a substitute separately from an exact match. | Full, partial and no stock; expired ignored; different strength not offered |
| F17 | Doctor, Patient | `Prescription`, `PrescriptionItem` | Created from an F8 `Encounter` by its treating doctor. Old versions stay read-only. Use a random verification code. The PDF needs a package (rule 4). | No items; quantity 0; another doctor's visit; edit keeps the old version |
| F18 | Doctor | `DrugInteraction`, `InteractionAlert` | Use `GetActiveAllergiesAsync`. Store each pair once, in a fixed order. Check on the server when saving; record who acknowledged. | Allergy match ignoring case; pair in either order; save without acknowledging; resolved allergy ignored |
| F19 | Pharmacist, Patient | `PharmacyOrder`, `OrderItem` | Deduct with conditional updates in one transaction. Only the latest prescription version can be filled. | Wrong code; order spans two batches; simultaneous fills; overfilling; rollback on failure |
| F20 | Admin | `AnalyticsService` | Aggregation in repositories. Group by Dhaka hours. Neutralise CSV cells starting with `= + - @`. | Empty range; end before start; no visits (no division by zero); both end dates included |

### 5.6 Open questions – ask the team first

| Feature | Question |
|---|---|
| F3 | Changes are refused within 2 h of the start, so what counts as a "late cancellation"? |
| F3, F14 | Does an automatic cancellation for not confirming count towards the booking block? |
| F14 | What happens to appointments booked less than 24 h or less than 2 h ahead? |
| F11 | How long is the no-show grace period? Which roles may make each transition? |
| F12 | Does a doctor need consent before the first visit? Is there an emergency override? |
| F9 | Who collects samples and uploads results (there is no lab role)? Which file size limit? |
| F10 | How is the estimated wait calculated? Who may mark an emergency? |
| F18 | Can the doctor acknowledge every severity, or are the worst ones blocked outright? |
| F15 | Who sets the low-stock threshold, and is it per medicine or per pharmacy? |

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

## F8 – Patient Health Record & Medical History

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

## Third-party packages
| Package | Purpose |
|---|---|
| MongoDB.Driver | MongoDB access from C# |
| xunit.v3, NSubstitute (tests only) | Unit tests and test doubles |
| Bootstrap 5.3 (CDN) | Layout and form styling |
