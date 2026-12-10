// Creates the MediTrak database: collections, validation rules and indexes. Safe to run again: nothing is deleted.
//
//   mongosh "<connection string>" --file database/setup-database.js
//
// Database name: "meditrack" (the app's default), or the environment variable MEDITRAK_DB.
// The index names match Data/DbSeeder.cs, which also creates them when the app starts.

const target = db.getSiblingDB(process.env.MEDITRAK_DB || 'meditrack');

const id = { bsonType: 'objectId' };
const date = { bsonType: 'date' };
const bool = { bsonType: 'bool' };
const text = { bsonType: 'string' };
const filledText = { bsonType: 'string', minLength: 1 };
const optional = (type, rules = {}) => ({ bsonType: [].concat(type, 'null'), ...rules });
const number = (minimum, maximum) => optional(['int', 'long', 'double'], { minimum, maximum });
const oneOf = (...values) => ({ enum: values });

const collections = {
  users: {
    required: ['name', 'email', 'passwordHash', 'role', 'isActive', 'createdAt'],
    properties: {
      name: text, email: filledText, passwordHash: text,
      role: oneOf('Patient', 'Doctor', 'Receptionist', 'Pharmacist', 'Admin'),
      isActive: bool, failedLoginCount: { bsonType: 'int', minimum: 0 },
      lockoutEnd: optional('date'), lastLoginAt: optional('date'), createdAt: date
    }
  },

  // F8: one document per clinic visit. Vitals are embedded because they are always read with the visit.
  encounters: {
    required: ['patientId', 'doctorId', 'doctorName', 'visitDate', 'chiefComplaint', 'notes', 'vitals',
               'diagnosisCode', 'diagnosisDescription', 'createdAt'],
    properties: {
      patientId: id, doctorId: id, doctorName: text, appointmentId: optional('objectId'),
      visitDate: date, chiefComplaint: filledText, notes: filledText,
      vitals: {
        bsonType: 'object',
        properties: {
          temperatureC: number(30, 45), pulseBpm: number(20, 250), systolicBp: number(50, 260), diastolicBp: number(30, 160),
          respiratoryRate: number(5, 60), spO2: number(50, 100), weightKg: number(0.5, 400), heightCm: number(30, 250)
        }
      },
      diagnosisCode: { bsonType: 'string', pattern: '^[A-TV-Z][0-9][0-9AB](\\.[0-9A-TV-Z]{1,4})?$' },
      diagnosisDescription: filledText, createdAt: date, updatedAt: optional('date')
    }
  },

  // F8: allergies, chronic conditions and surgeries.
  medicalHistory: {
    required: ['patientId', 'type', 'description', 'normalizedDescription', 'status',
               'recordedByDoctorId', 'recordedByName', 'createdAt'],
    properties: {
      patientId: id, type: oneOf('Allergy', 'ChronicCondition', 'Surgery'),
      description: filledText, normalizedDescription: filledText,
      severity: oneOf('Mild', 'Moderate', 'Severe', null), reaction: optional('string'),
      onsetDate: optional('date'), notes: optional('string'), status: oneOf('Active', 'Resolved'),
      recordedByDoctorId: id, recordedByName: text, createdAt: date,
      updatedAt: optional('date'), resolvedAt: optional('date'), resolvedByName: optional('string')
    },
    // An allergy must have a severity.
    anyOf: [
      { properties: { type: oneOf('ChronicCondition', 'Surgery') } },
      { required: ['severity'], properties: { severity: oneOf('Mild', 'Moderate', 'Severe') } }
    ]
  }
};

const existing = target.getCollectionNames();
for (const [name, schema] of Object.entries(collections)) {
  // "moderate": documents saved before these rules existed can still be updated.
  const rules = { validator: { $jsonSchema: { bsonType: 'object', ...schema } }, validationLevel: 'moderate', validationAction: 'error' };
  if (existing.includes(name)) target.runCommand({ collMod: name, ...rules });
  else target.createCollection(name, rules);
}

target.users.createIndex({ email: 1 }, { name: 'ux_users_email', unique: true });
target.encounters.createIndex({ patientId: 1, visitDate: -1 }, { name: 'ix_encounters_patient_visitDate' });
target.encounters.createIndex({ doctorId: 1, createdAt: -1 }, { name: 'ix_encounters_doctor_createdAt' });
target.medicalHistory.createIndex({ patientId: 1, type: 1, status: 1 }, { name: 'ix_history_patient_type_status' });
target.medicalHistory.createIndex({ patientId: 1, type: 1, normalizedDescription: 1 },
  { name: 'ux_history_active_entry', unique: true, partialFilterExpression: { status: 'Active' } });

print(`Database "${target.getName()}" is ready:`);
for (const name of Object.keys(collections))
  print(`  ${name}: ${target[name].countDocuments({})} documents, indexes ${target[name].getIndexes().map(i => i.name).join(', ')}`);
