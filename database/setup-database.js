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
  },

  hospitals: {
    required: ['name', 'address', 'isActive', 'createdAt'],
    properties: {
      name: filledText, address: filledText, phone: optional('string'), email: optional('string'),
      isActive: bool, createdAt: date
    }
  },

  departments: {
    required: ['hospitalId', 'name', 'code', 'isActive', 'createdAt'],
    properties: {
      hospitalId: id, name: filledText, code: filledText, description: optional('string'),
      isActive: bool, createdAt: date
    }
  },

  pharmacies: {
    required: ['name', 'address', 'isActive', 'createdAt'],
    properties: {
      name: filledText, address: filledText, phone: optional('string'), email: optional('string'),
      isActive: bool, createdAt: date
    }
  },

  // Profile _id is the corresponding users._id; no second doctor or patient identifier exists.
  doctorProfiles: {
    required: ['specialty', 'consultationFee', 'licenceNumber', 'verificationStatus',
               'ratingAverage', 'ratingCount', 'createdAt'],
    properties: {
      specialty: filledText, departmentId: optional('objectId'),
      consultationFee: { bsonType: 'decimal', minimum: 0 }, licenceNumber: filledText,
      verificationStatus: oneOf('Pending', 'Approved', 'Rejected', 'Suspended'),
      ratingAverage: { bsonType: ['double', 'int', 'long'], minimum: 0, maximum: 5 },
      ratingCount: { bsonType: 'int', minimum: 0 }, createdAt: date, updatedAt: optional('date')
    }
  },

  patientProfiles: {
    required: ['createdAt'],
    properties: {
      phone: optional('string'), dateOfBirth: optional('date'), blockedUntil: optional('date'),
      bookingPolicyStrikes: optional('array', { items: date }),
      createdAt: date, updatedAt: optional('date')
    }
  },

  availabilityTemplates: {
    required: ['doctorId', 'hospitalId', 'dayOfWeek', 'startTime', 'endTime',
               'slotDurationMinutes', 'breaks', 'isActive', 'createdAt'],
    properties: {
      doctorId: id, hospitalId: id,
      dayOfWeek: oneOf('Sunday', 'Monday', 'Tuesday', 'Wednesday', 'Thursday', 'Friday', 'Saturday'),
      startTime: filledText, endTime: filledText,
      slotDurationMinutes: { bsonType: 'int', minimum: 5, maximum: 240 },
      breaks: { bsonType: 'array', items: { bsonType: 'object',
        required: ['startTime', 'endTime'],
        properties: { startTime: filledText, endTime: filledText } } },
      isActive: bool, createdAt: date, updatedAt: optional('date')
    }
  },

  slots: {
    required: ['doctorId', 'hospitalId', 'availabilityTemplateId', 'startUtc', 'endUtc', 'status', 'createdAt'],
    properties: {
      doctorId: id, hospitalId: id, availabilityTemplateId: id,
      startUtc: date, endUtc: date,
      status: oneOf('Open', 'Held', 'Booked', 'Blocked'),
      heldUntil: optional('date'), appointmentId: optional('objectId'), createdAt: date
    }
  },

  // F2: one document per booking. isActive is true while the status still holds the slot
  // (Booked, Confirmed, CheckedIn, InConsultation); the unique partial indexes below rely on it.
  appointments: {
    required: ['slotId', 'patientId', 'patientName', 'doctorId', 'doctorName', 'hospitalId', 'hospitalName',
               'startUtc', 'endUtc', 'clinicDate', 'status', 'isActive', 'bookedByUserId', 'bookedByRole',
               'rescheduleCount', 'createdAt'],
    properties: {
      slotId: id, patientId: id, patientName: text, doctorId: id, doctorName: text,
      hospitalId: id, hospitalName: text, startUtc: date, endUtc: date,
      clinicDate: { bsonType: 'string', pattern: '^[0-9]{4}-[0-9]{2}-[0-9]{2}$' },
      status: oneOf('Booked', 'Confirmed', 'CheckedIn', 'InConsultation', 'Completed', 'Cancelled', 'NoShow'),
      isActive: bool, bookedByUserId: id, bookedByRole: oneOf('Patient', 'Receptionist'),
      rescheduleCount: { bsonType: 'int', minimum: 0 }, createdAt: date, updatedAt: optional('date'),
      cancelledAt: optional('date'), cancellationReason: optional('string')
    }
  },

  // F13: one patient review per completed appointment.
  feedback: {
    required: ['appointmentId', 'patientId', 'patientName', 'doctorId', 'doctorName', 'rating', 'isHidden', 'createdAt'],
    properties: {
      appointmentId: id, patientId: id, patientName: text, doctorId: id, doctorName: text,
      rating: { bsonType: 'int', minimum: 1, maximum: 5 }, comment: optional('string'), createdAt: date,
      isHidden: bool, hiddenReason: optional('string'),
      moderatedByUserId: optional('objectId'), moderatedByName: optional('string'), moderatedAt: optional('date')
    }
  },

  // F9: one lab test or outside report. The files are in GridFS (labReports.files and labReports.chunks).
  labOrders: {
    required: ['source', 'status', 'patientId', 'patientName', 'doctorId', 'doctorName', 'testName', 'testKey', 'createdAt'],
    properties: {
      source: oneOf('Ordered', 'Outside'), status: oneOf('Ordered', 'SampleCollected', 'ResultUploaded', 'Reviewed'),
      patientId: id, patientName: text, doctorId: id, doctorName: text, encounterId: optional('objectId'),
      testName: filledText, testKey: filledText, instructions: optional('string'), createdAt: date,
      collectedAt: optional('date'), collectedByUserId: optional('objectId'), collectedByName: optional('string'),
      file: optional('object', {
        required: ['fileId', 'name', 'contentType', 'size', 'uploadedAt', 'uploadedByUserId', 'uploadedByName'],
        properties: {
          fileId: id, name: filledText, contentType: oneOf('application/pdf', 'image/jpeg', 'image/png'),
          size: { bsonType: 'int', minimum: 1, maximum: 5242880 }, uploadedAt: date, uploadedByUserId: id, uploadedByName: text
        }
      }),
      reviewedAt: optional('date'), reviewComment: optional('string')
    }
  },

  // F14: one request to confirm per appointment start time.
  reminders: {
    required: ['appointmentId', 'patientId', 'startUtc', 'status', 'attemptedAt'],
    properties: {
      appointmentId: id, patientId: id, startUtc: date,
      status: oneOf('Pending', 'Sent', 'Confirmed', 'Cancelled', 'AutoCancelled'),
      attemptedAt: date, sentAt: optional('date'), closedAt: optional('date'), notificationId: optional('objectId')
    }
  },

  // F5: one patient waiting for one doctor on one Dhaka day. isActive is true while Waiting or Offered.
  waitlistEntries: {
    required: ['patientId', 'doctorId', 'doctorName', 'clinicDate', 'status', 'isActive', 'joinedAt'],
    properties: {
      patientId: id, doctorId: id, doctorName: text,
      clinicDate: { bsonType: 'string', pattern: '^[0-9]{4}-[0-9]{2}-[0-9]{2}$' },
      status: oneOf('Waiting', 'Offered', 'Accepted', 'Declined', 'Expired', 'Left', 'Closed'),
      isActive: bool, joinedAt: date, offeredSlotId: optional('objectId'), offerStartUtc: optional('date'),
      offerHospitalName: optional('string'), offerExpiresAt: optional('date'),
      appointmentId: optional('objectId'), updatedAt: optional('date')
    }
  },

  // F10: one token per checked-in appointment; token numbers are unique per doctor and Dhaka day.
  queueTokens: {
    required: ['appointmentId', 'doctorId', 'doctorName', 'patientId', 'patientName', 'hospitalId',
               'clinicDate', 'tokenNumber', 'isEmergency', 'status', 'checkedInAt', 'checkedInByUserId'],
    properties: {
      appointmentId: id, doctorId: id, doctorName: text, patientId: id, patientName: text, hospitalId: id,
      clinicDate: { bsonType: 'string', pattern: '^[0-9]{4}-[0-9]{2}-[0-9]{2}$' },
      tokenNumber: { bsonType: 'int', minimum: 1 }, isEmergency: bool,
      status: oneOf('Waiting', 'Called', 'InConsultation', 'Done', 'Skipped'),
      checkedInAt: date, checkedInByUserId: id, calledAt: optional('date'), completedAt: optional('date')
    }
  },
  // The string _id is "<doctorId>|<yyyy-MM-dd>"; MongoDB atomically increments seq.
  queueCounters: {
    required: ['seq'],
    properties: { seq: { bsonType: ['int', 'long'], minimum: 1 } }
  },

  // F15: the shared medicine catalog. The normalized copies serve the unique index and F16's substitutes.
  medicines: {
    required: ['genericName', 'brandName', 'strength', 'form', 'normalizedGenericName', 'normalizedBrandName',
               'normalizedStrength', 'isActive', 'createdAt'],
    properties: {
      genericName: filledText, brandName: filledText, strength: filledText,
      form: oneOf('Tablet', 'Capsule', 'Syrup', 'Suspension', 'Injection', 'Cream', 'Ointment', 'Drops', 'Inhaler', 'Other'),
      normalizedGenericName: filledText, normalizedBrandName: filledText, normalizedStrength: filledText,
      drugGroup: optional('string'),
      isActive: bool, createdAt: date, updatedAt: optional('date')
    }
  },

  // F17: one version of a visit's prescription. F18's acknowledged alerts and F19's dispensed units are kept inside it.
  prescriptions: {
    required: ['encounterId', 'version', 'isLatest', 'patientId', 'patientName', 'doctorId', 'doctorName',
               'verificationCode', 'items', 'alerts', 'dispensedTotal', 'createdAt'],
    properties: {
      encounterId: id, version: { bsonType: 'int', minimum: 1 }, isLatest: bool,
      patientId: id, patientName: filledText, doctorId: id, doctorName: filledText, verificationCode: filledText,
      items: {
        bsonType: 'array', minItems: 1,
        items: {
          bsonType: 'object',
          required: ['medicineId', 'genericName', 'brandName', 'strength', 'form', 'dosage', 'frequency', 'durationDays', 'quantity', 'dispensed'],
          properties: {
            medicineId: id, genericName: filledText, brandName: filledText, strength: filledText, form: filledText,
            dosage: filledText, frequency: filledText, durationDays: { bsonType: 'int', minimum: 1 },
            quantity: { bsonType: 'int', minimum: 1 }, dispensed: { bsonType: 'int', minimum: 0 }, instructions: optional('string')
          }
        }
      },
      alerts: {
        bsonType: 'array',
        items: {
          bsonType: 'object',
          required: ['key', 'kind', 'severity', 'message', 'acknowledgedByDoctorId', 'acknowledgedByName', 'acknowledgedAt'],
          properties: {
            key: filledText, kind: oneOf('Allergy', 'Interaction'), severity: oneOf('Mild', 'Moderate', 'Severe'),
            message: filledText, acknowledgedByDoctorId: id, acknowledgedByName: filledText, acknowledgedAt: date
          }
        }
      },
      dispensedTotal: { bsonType: 'int', minimum: 0 }, createdAt: date
    }
  },

  // F18: one pair of generic names, in alphabetical order. The app fills it at start-up (InteractionSeeder).
  drugInteractions: {
    required: ['genericA', 'genericB', 'severity', 'description'],
    properties: {
      genericA: filledText, genericB: filledText, severity: oneOf('Mild', 'Moderate', 'Severe'), description: filledText
    }
  },

  // F19: what one pharmacy hands out for a prescription in one go, and from which batches.
  pharmacyOrders: {
    required: ['prescriptionId', 'pharmacyId', 'pharmacyName', 'patientId', 'patientName', 'status', 'items',
               'filledByUserId', 'filledByName', 'createdAt'],
    properties: {
      prescriptionId: id, pharmacyId: id, pharmacyName: filledText, patientId: id, patientName: filledText,
      status: oneOf('Preparing', 'Ready', 'Collected', 'Cancelled'),
      items: {
        bsonType: 'array', minItems: 1,
        items: {
          bsonType: 'object',
          required: ['prescribedMedicineId', 'medicineId', 'medicineName', 'quantity', 'batches'],
          properties: {
            prescribedMedicineId: id, medicineId: id, medicineName: filledText, quantity: { bsonType: 'int', minimum: 1 },
            batches: {
              bsonType: 'array', minItems: 1,
              items: {
                bsonType: 'object', required: ['batchId', 'batchNumber', 'quantity'],
                properties: { batchId: id, batchNumber: filledText, quantity: { bsonType: 'int', minimum: 1 } }
              }
            }
          }
        }
      },
      filledByUserId: id, filledByName: filledText, createdAt: date, updatedAt: optional('date')
    }
  },

  // F15: one batch of one medicine in one pharmacy. expiryDate is a calendar date stored as UTC midnight.
  inventoryBatches: {
    required: ['pharmacyId', 'medicineId', 'batchNumber', 'quantity', 'expiryDate', 'createdAt'],
    properties: {
      pharmacyId: id, medicineId: id, batchNumber: filledText,
      quantity: { bsonType: 'int', minimum: 0 }, expiryDate: date, createdAt: date, updatedAt: optional('date')
    }
  },

  // F15: the low-stock limit of one medicine in one pharmacy.
  stockSettings: {
    required: ['pharmacyId', 'medicineId', 'lowStockThreshold', 'updatedAt'],
    properties: {
      pharmacyId: id, medicineId: id, lowStockThreshold: { bsonType: 'int', minimum: 0 }, updatedAt: date
    }
  },

  // F15: which pharmacy a pharmacist works at. _id is the users._id, like the other profiles.
  pharmacistProfiles: {
    required: ['pharmacyId', 'createdAt'],
    properties: { pharmacyId: id, createdAt: date, updatedAt: optional('date') }
  },

  // F12: the patient's latest decision about one doctor.
  accessConsents: {
    required: ['patientId', 'doctorId', 'doctorName', 'status', 'decidedAt'],
    properties: { patientId: id, doctorId: id, doctorName: text, status: oneOf('Granted', 'Revoked'), decidedAt: date }
  },

  // F12: every attempt to open a record, allowed or refused. The app only ever adds entries.
  accessLogs: {
    required: ['patientId', 'actorId', 'actorName', 'actorRole', 'area', 'allowed', 'basis', 'at'],
    properties: {
      patientId: id, actorId: id, actorName: text, actorRole: oneOf('Patient', 'Doctor', 'Receptionist', 'Pharmacist', 'Admin'),
      area: oneOf('HealthRecord', 'Visit', 'HistoryEntry', 'Prescription', 'LabReport', 'EmergencyRequest'), allowed: bool,
      basis: oneOf('None', 'OwnRecord', 'Consent', 'Appointment', 'Emergency'), reason: optional('string'), at: date
    }
  },

  notifications: {
    required: ['recipientUserId', 'category', 'title', 'message', 'isRead', 'createdAt'],
    properties: {
      recipientUserId: id,
      category: oneOf('System', 'Appointment', 'Prescription', 'Queue', 'MedicalRecord', 'Pharmacy'),
      title: filledText, message: filledText, actionUrl: optional('string'),
      isRead: bool, createdAt: date, readAt: optional('date')
    }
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

target.hospitals.createIndex({ name: 1 }, { name: 'ux_hospitals_name', unique: true });
target.departments.createIndex({ hospitalId: 1, code: 1 }, { name: 'ux_departments_hospital_code', unique: true });
target.pharmacies.createIndex({ name: 1 }, { name: 'ux_pharmacies_name', unique: true });
target.doctorProfiles.createIndex({ licenceNumber: 1 }, { name: 'ux_doctorProfiles_licence', unique: true });
target.queueTokens.createIndex(
  { doctorId: 1, clinicDate: 1, tokenNumber: 1 },
  { name: 'ux_queue_doctor_day_token', unique: true });
target.queueTokens.createIndex(
  { appointmentId: 1 },
  { name: 'ux_queue_appointment', unique: true });
target.queueTokens.createIndex(
  { doctorId: 1, clinicDate: 1, status: 1 },
  { name: 'ix_queue_doctor_day_status' });

target.notifications.createIndex({ recipientUserId: 1, createdAt: -1 }, { name: 'ix_notifications_recipient_createdAt' });
target.notifications.createIndex({ recipientUserId: 1, isRead: 1, createdAt: -1 }, { name: 'ix_notifications_recipient_unread' });
target.availabilityTemplates.createIndex(
  { doctorId: 1, hospitalId: 1, dayOfWeek: 1 },
  { name: 'ix_availabilityTemplates_doctor_hospital_day' });
target.availabilityTemplates.createIndex(
  { doctorId: 1, isActive: 1 },
  { name: 'ix_availabilityTemplates_doctor_active' });
target.slots.createIndex(
  { doctorId: 1, startUtc: 1 },
  { name: 'ux_slots_doctor_startUtc', unique: true });
target.slots.createIndex(
  { hospitalId: 1, startUtc: 1 },
  { name: 'ix_slots_hospital_startUtc' });
target.slots.createIndex(
  { doctorId: 1, status: 1, startUtc: 1 },
  { name: 'ix_slots_doctor_status_startUtc' });

target.appointments.createIndex(
  { patientId: 1, doctorId: 1, clinicDate: 1 },
  { name: 'ux_appointments_patient_doctor_day', unique: true, partialFilterExpression: { isActive: true } });
target.appointments.createIndex(
  { slotId: 1 },
  { name: 'ux_appointments_active_slot', unique: true, partialFilterExpression: { isActive: true } });
target.appointments.createIndex({ patientId: 1, startUtc: 1 }, { name: 'ix_appointments_patient_startUtc' });
target.appointments.createIndex({ doctorId: 1, startUtc: 1 }, { name: 'ix_appointments_doctor_startUtc' });
target.appointments.createIndex({ status: 1, isActive: 1, startUtc: 1 }, { name: 'ix_appointments_status_isActive_startUtc' });

target.feedback.createIndex({ appointmentId: 1 }, { name: 'ux_feedback_appointment', unique: true });
target.feedback.createIndex({ doctorId: 1, isHidden: 1, createdAt: -1 }, { name: 'ix_feedback_doctor_isHidden_createdAt' });
target.feedback.createIndex({ patientId: 1 }, { name: 'ix_feedback_patient' });
target.feedback.createIndex({ isHidden: 1, createdAt: -1 }, { name: 'ix_feedback_isHidden_createdAt' });

target.labOrders.createIndex({ encounterId: 1, testKey: 1 },
  { name: 'ux_labOrders_encounter_test', unique: true, partialFilterExpression: { source: 'Ordered' } });
target.labOrders.createIndex({ patientId: 1, createdAt: -1 }, { name: 'ix_labOrders_patient_createdAt' });
target.labOrders.createIndex({ status: 1, createdAt: 1 }, { name: 'ix_labOrders_status_createdAt' });
target.labOrders.createIndex({ doctorId: 1, status: 1, createdAt: 1 }, { name: 'ix_labOrders_doctor_status_createdAt' });

target.reminders.createIndex({ appointmentId: 1, startUtc: 1 }, { name: 'ux_reminders_appointment_startUtc', unique: true });
target.reminders.createIndex({ status: 1, startUtc: 1 }, { name: 'ix_reminders_status_startUtc' });

target.waitlistEntries.createIndex(
  { patientId: 1, doctorId: 1, clinicDate: 1 },
  { name: 'ux_waitlist_patient_doctor_day', unique: true, partialFilterExpression: { isActive: true } });
target.waitlistEntries.createIndex(
  { offeredSlotId: 1 },
  { name: 'ux_waitlist_offered_slot', unique: true, partialFilterExpression: { status: 'Offered' } });
target.waitlistEntries.createIndex(
  { doctorId: 1, clinicDate: 1, status: 1, joinedAt: 1 },
  { name: 'ix_waitlist_doctor_day_status_joinedAt' });

target.medicines.createIndex(
  { normalizedGenericName: 1, normalizedStrength: 1, normalizedBrandName: 1, form: 1 },
  { name: 'ux_medicines_generic_strength_brand_form', unique: true });
target.inventoryBatches.createIndex(
  { pharmacyId: 1, medicineId: 1, batchNumber: 1 },
  { name: 'ux_inventory_pharmacy_medicine_batch', unique: true });
target.inventoryBatches.createIndex(
  { pharmacyId: 1, medicineId: 1, expiryDate: 1 },
  { name: 'ix_inventory_pharmacy_medicine_expiry' });
target.stockSettings.createIndex(
  { pharmacyId: 1, medicineId: 1 },
  { name: 'ux_stockSettings_pharmacy_medicine', unique: true });

target.prescriptions.createIndex({ encounterId: 1, version: 1 }, { name: 'ux_prescriptions_encounter_version', unique: true });
target.prescriptions.createIndex({ encounterId: 1 },
  { name: 'ux_prescriptions_encounter_latest', unique: true, partialFilterExpression: { isLatest: true } });
target.prescriptions.createIndex({ verificationCode: 1 }, { name: 'ux_prescriptions_verificationCode', unique: true });
target.prescriptions.createIndex({ patientId: 1, createdAt: -1 }, { name: 'ix_prescriptions_patient_createdAt' });
target.prescriptions.createIndex({ createdAt: 1 }, { name: 'ix_prescriptions_createdAt' });
target.drugInteractions.createIndex({ genericA: 1, genericB: 1 }, { name: 'ux_drugInteractions_pair', unique: true });
target.pharmacyOrders.createIndex({ pharmacyId: 1, createdAt: -1 }, { name: 'ix_pharmacyOrders_pharmacy_createdAt' });
target.pharmacyOrders.createIndex({ patientId: 1, createdAt: -1 }, { name: 'ix_pharmacyOrders_patient_createdAt' });
target.accessConsents.createIndex({ patientId: 1, doctorId: 1 }, { name: 'ux_accessConsents_patient_doctor', unique: true });
target.accessLogs.createIndex({ patientId: 1, at: -1 }, { name: 'ix_accessLogs_patient_at' });
target.accessLogs.createIndex({ patientId: 1, actorId: 1, area: 1, at: -1 }, { name: 'ix_accessLogs_patient_actor_area_at' });

print(`Database "${target.getName()}" is ready:`);
for (const name of Object.keys(collections))
  print(`  ${name}: ${target[name].countDocuments({})} documents, indexes ${target[name].getIndexes().map(i => i.name).join(', ')}`);
