using MediTrack.Web.Models;
using MediTrack.Web.Repositories;
using MongoDB.Bson;
using MongoDB.Driver;

namespace MediTrack.Tests.Repositories;

[Collection("mongo")]
public sealed class QueueRepositoryTests(MongoFixture fixture)
{
    [Fact]
    public async Task Twenty_simultaneous_counter_updates_return_unique_sequential_numbers()
    {
        var doctorId = ObjectId.GenerateNewId().ToString();
        var date = "2026-04-01";
        var repository = new QueueRepository(fixture.Context);

        var numbers = await Task.WhenAll(Enumerable.Range(0, 20)
            .Select(_ => repository.NextTokenNumberAsync(doctorId, date)));

        Assert.Equal(Enumerable.Range(1, 20), numbers.Order().ToArray());
    }

    [Fact]
    public async Task Counter_restarts_for_a_new_clinic_day()
    {
        var doctorId = ObjectId.GenerateNewId().ToString();
        var repository = new QueueRepository(fixture.Context);

        Assert.Equal(1, await repository.NextTokenNumberAsync(doctorId, "2026-04-02"));
        Assert.Equal(2, await repository.NextTokenNumberAsync(doctorId, "2026-04-02"));
        Assert.Equal(1, await repository.NextTokenNumberAsync(doctorId, "2026-04-03"));
    }

    [Fact]
    public async Task Check_in_updates_appointment_and_inserts_token_together()
    {
        var context = fixture.RequireTransactions();
        var repository = new QueueRepository(context);
        var appointment = NewAppointment();
        appointment.Status = AppointmentStatus.Confirmed;
        await context.Appointments.InsertOneAsync(appointment);
        var token = NewToken(appointment);

        var result = await repository.CheckInAsync(token, appointment, DateTime.UtcNow);

        Assert.Equal(QueueWriteResult.Success, result);
        Assert.Equal(AppointmentStatus.CheckedIn,
            (await context.Appointments.Find(a => a.Id == appointment.Id).SingleAsync()).Status);
        Assert.Equal(token.Id, (await context.QueueTokens.Find(t => t.AppointmentId == appointment.Id).SingleAsync()).Id);
    }

    [Fact]
    public async Task Duplicate_appointment_token_rolls_back_the_appointment_update()
    {
        var context = fixture.RequireTransactions();
        var repository = new QueueRepository(context);
        var appointment = NewAppointment();
        appointment.Status = AppointmentStatus.Confirmed;
        await context.Appointments.InsertOneAsync(appointment);
        var existing = NewToken(appointment);
        await context.QueueTokens.InsertOneAsync(existing);

        var result = await repository.CheckInAsync(NewToken(appointment), appointment, DateTime.UtcNow);

        Assert.Equal(QueueWriteResult.AlreadyCheckedIn, result);
        var stored = await context.Appointments.Find(a => a.Id == appointment.Id).SingleAsync();
        Assert.Equal(AppointmentStatus.Confirmed, stored.Status);
        Assert.True(stored.IsActive);
    }

    [Fact]
    public async Task Check_in_rejects_a_booked_appointment_until_the_patient_confirms_it()
    {
        var context = fixture.RequireTransactions();
        var repository = new QueueRepository(context);
        var appointment = NewAppointment();
        await context.Appointments.InsertOneAsync(appointment);

        var result = await repository.CheckInAsync(NewToken(appointment), appointment, DateTime.UtcNow);

        Assert.Equal(QueueWriteResult.NotFound, result);
        Assert.Equal(AppointmentStatus.Booked,
            (await context.Appointments.Find(a => a.Id == appointment.Id).SingleAsync()).Status);
        Assert.Equal(0, await context.QueueTokens.CountDocumentsAsync(t => t.AppointmentId == appointment.Id));
    }

    [Fact]
    public async Task Call_next_prefers_emergency_and_completion_finishes_the_appointment()
    {
        var context = fixture.RequireTransactions();
        var repository = new QueueRepository(context);
        var regularAppointment = NewAppointment();
        regularAppointment.Status = AppointmentStatus.CheckedIn;
        regularAppointment.DoctorId = ObjectId.GenerateNewId().ToString();
        var emergencyAppointment = NewAppointment();
        emergencyAppointment.Status = AppointmentStatus.CheckedIn;
        emergencyAppointment.DoctorId = regularAppointment.DoctorId;
        await context.Appointments.InsertManyAsync([regularAppointment, emergencyAppointment]);

        var regular = NewToken(regularAppointment);
        regular.TokenNumber = 1;
        regular.CheckedInAt = DateTime.UtcNow.AddMinutes(-20);
        var emergency = NewToken(emergencyAppointment);
        emergency.TokenNumber = 2;
        emergency.IsEmergency = true;
        emergency.CheckedInAt = DateTime.UtcNow.AddMinutes(-5);
        await context.QueueTokens.InsertManyAsync([regular, emergency]);

        var called = await repository.CallNextAsync(regular.DoctorId, regular.ClinicDate, DateTime.UtcNow);

        Assert.Equal(QueueWriteResult.Success, called.Outcome);
        Assert.Equal(emergency.Id, called.Token!.Id);
        var appointment = await context.Appointments.Find(a => a.Id == emergencyAppointment.Id).SingleAsync();
        Assert.Equal(AppointmentStatus.InConsultation, appointment.Status);

        var completed = await repository.CompleteAsync(emergency.Id!, emergency.DoctorId, DateTime.UtcNow);
        Assert.Equal(QueueWriteResult.Success, completed);
        var finalToken = await context.QueueTokens.Find(t => t.Id == emergency.Id).SingleAsync();
        var finalAppointment = await context.Appointments.Find(a => a.Id == emergencyAppointment.Id).SingleAsync();
        Assert.Equal(QueueTokenStatus.Done, finalToken.Status);
        Assert.Equal(AppointmentStatus.Completed, finalAppointment.Status);
        Assert.False(finalAppointment.IsActive);
    }

    [Fact]
    public async Task Standalone_server_reports_transactions_unsupported()
    {
        if (fixture.SupportsTransactions)
            return;

        var context = fixture.Context;
        var repository = new QueueRepository(context);
        var appointment = NewAppointment();
        await context.Appointments.InsertOneAsync(appointment);

        var result = await repository.CheckInAsync(NewToken(appointment), appointment, DateTime.UtcNow);

        Assert.Equal(QueueWriteResult.TransactionsUnsupported, result);
        var stored = await context.Appointments.Find(a => a.Id == appointment.Id).SingleAsync();
        Assert.Equal(AppointmentStatus.Booked, stored.Status);
    }

    private static Appointment NewAppointment() => new()
    {
        Id = ObjectId.GenerateNewId().ToString(),
        SlotId = ObjectId.GenerateNewId().ToString(),
        PatientId = ObjectId.GenerateNewId().ToString(),
        PatientName = "Queue test patient",
        DoctorId = ObjectId.GenerateNewId().ToString(),
        DoctorName = "Queue test doctor",
        HospitalId = ObjectId.GenerateNewId().ToString(),
        HospitalName = "Queue test hospital",
        StartUtc = DateTime.UtcNow.AddMinutes(10),
        EndUtc = DateTime.UtcNow.AddMinutes(40),
        ClinicDate = "2026-04-01",
        Status = AppointmentStatus.Booked,
        IsActive = true,
        BookedByUserId = ObjectId.GenerateNewId().ToString(),
        BookedByRole = Role.Receptionist,
        CreatedAt = DateTime.UtcNow
    };

    private static QueueToken NewToken(Appointment appointment) => new()
    {
        Id = ObjectId.GenerateNewId().ToString(),
        AppointmentId = appointment.Id!,
        DoctorId = appointment.DoctorId,
        DoctorName = appointment.DoctorName,
        PatientId = appointment.PatientId,
        PatientName = appointment.PatientName,
        HospitalId = appointment.HospitalId,
        ClinicDate = appointment.ClinicDate,
        TokenNumber = 1,
        IsEmergency = false,
        Status = QueueTokenStatus.Waiting,
        CheckedInAt = DateTime.UtcNow,
        CheckedInByUserId = ObjectId.GenerateNewId().ToString()
    };
}
