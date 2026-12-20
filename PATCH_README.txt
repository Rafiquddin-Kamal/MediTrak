MediTrak F11 No-show test patch

Files included:
- Services/VisitStatusService.cs
- tests/MediTrak.Tests/Services/VisitStatusServiceTests.cs
- tests/MediTrak.Tests/Repositories/AppointmentRepositoryTests.cs

Apply:
1. Make sure you are in the MediTrak project root (the folder containing MediTrak.Web.csproj).
2. Extract this ZIP into that folder and allow the three listed files to be overwritten.
3. Open PowerShell in the project root and run:

   dotnet build .\MediTrak.Web.csproj
   dotnet test .\tests\MediTrak.Tests\MediTrak.Tests.csproj

MongoDB integration tests use the existing MongoFixture. They connect to MEDITRAK_TEST_MONGO if set, otherwise mongodb://localhost:27017. They create a uniquely named temporary database and drop it after the fixture completes. If MongoDB is unavailable, those tests are skipped by the existing fixture.

No Git reset, clean, commit, or push is performed. No existing files outside the three listed files are changed by this patch.
