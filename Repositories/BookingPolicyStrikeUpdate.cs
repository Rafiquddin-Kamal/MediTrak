using MediTrack.Web.Models;
using MongoDB.Bson;
using MongoDB.Driver;

namespace MediTrack.Web.Repositories;

/// <summary>One atomic MongoDB update used whenever an F3 policy strike is recorded.</summary>
internal static class BookingPolicyStrikeUpdate
{
    public static UpdateDefinition<PatientProfile> Create(DateTime nowUtc)
    {
        var cutoff = nowUtc.AddDays(-30);
        var pipeline = PipelineDefinition<PatientProfile, PatientProfile>.Create(
            new BsonDocument("$set", new BsonDocument
            {
                { "bookingPolicyStrikes", new BsonDocument("$concatArrays", new BsonArray
                    {
                        new BsonDocument("$filter", new BsonDocument
                        {
                            { "input", new BsonDocument("$ifNull", new BsonArray { "$bookingPolicyStrikes", new BsonArray() }) },
                            { "as", "strike" },
                            { "cond", new BsonDocument("$gt", new BsonArray { "$$strike", new BsonDateTime(cutoff) }) }
                        }),
                        new BsonArray { new BsonDateTime(nowUtc) }
                    }) },
                { "updatedAt", new BsonDateTime(nowUtc) },
                { "createdAt", new BsonDocument("$ifNull", new BsonArray { "$createdAt", new BsonDateTime(nowUtc) }) }
            }),
            new BsonDocument("$set", new BsonDocument("blockedUntil", new BsonDocument("$cond", new BsonArray
            {
                new BsonDocument("$gte", new BsonArray { new BsonDocument("$size", "$bookingPolicyStrikes"), 3 }),
                new BsonDateTime(nowUtc.AddDays(7)),
                "$blockedUntil"
            }))));
        return new PipelineUpdateDefinition<PatientProfile>(pipeline);
    }
}
