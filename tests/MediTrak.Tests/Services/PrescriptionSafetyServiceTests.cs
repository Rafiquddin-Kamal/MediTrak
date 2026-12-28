using MediTrack.Web.Models;
using MediTrack.Web.Repositories;
using MediTrack.Web.Services;
using NSubstitute;

namespace MediTrack.Tests.Services;

/// <summary>F18: runs on the real HealthRecordService, so "active allergies" means the same here as in F8.</summary>
public class PrescriptionSafetyServiceTests : ServiceTestBase
{
    private readonly IDrugInteractionRepository _interactions = Substitute.For<IDrugInteractionRepository>();
    private readonly PrescriptionSafetyService _safety;

    public PrescriptionSafetyServiceTests()
    {
        _safety = new PrescriptionSafetyService(Service, _interactions);
        _interactions.GetAmongAsync(default!).ReturnsForAnyArgs([]);
        PatientHas();
    }

    private static Medicine Med(string generic, string brand, int id, string? group = null) => new()
    {
        Id = "64b0000000000000000000c" + id, GenericName = generic, BrandName = brand, Strength = "500 mg", DrugGroup = group,
        NormalizedGenericName = Medicine.NormalizeName(generic)
    };

    private void PatientHas(params MedicalHistoryItem[] activeAllergies) =>
        History.GetActiveAllergiesAsync(Sample.PatientId).Returns([.. activeAllergies]);

    private void KnownPair(string a, string b, AlertSeverity severity = AlertSeverity.Severe)
    {
        var pair = DrugInteraction.Pair(a, b);
        _interactions.GetAmongAsync(default!).ReturnsForAnyArgs(
            [new DrugInteraction { Id = Sample.ItemId, GenericA = pair.A, GenericB = pair.B, Severity = severity, Description = "Bleeding." }]);
    }

    private Task<IReadOnlyList<InteractionAlert>> Check(params Medicine[] medicines) => _safety.CheckAsync(Sample.PatientId, medicines);

    [Theory]
    [InlineData("AMOXICILLIN"), InlineData("moxacil"), InlineData("Penicillin"), InlineData("penicillin (injection)")]
    public async Task Allergy_matches_generic_brand_or_group_ignoring_case(string allergy)
    {
        PatientHas(Sample.Item(description: allergy));
        var alert = Assert.Single(await Check(Med("Amoxicillin", "Moxacil", 1, "Penicillin")));
        Assert.Equal(AlertKind.Allergy, alert.Kind);
        Assert.Equal(AlertSeverity.Severe, alert.Severity);
    }

    [Fact]
    public async Task Part_of_a_word_is_not_a_match()
    {
        PatientHas(Sample.Item(description: "Iron"));
        Assert.Empty(await Check(Med("Spironolactone", "Aldactone", 1)));
    }

    [Fact]
    public async Task Allergy_without_a_severity_counts_as_severe()
    {
        var allergy = Sample.Item();
        allergy.Severity = null;
        PatientHas(allergy);
        Assert.Equal(AlertSeverity.Severe, Assert.Single(await Check(Med("Penicillin", "Pen V", 1))).Severity);
    }

    [Fact]
    public async Task Pair_is_found_in_either_order_with_the_same_key()
    {
        KnownPair("Warfarin", "Ibuprofen");
        var (warfarin, ibuprofen) = (Med("Warfarin", "Warin", 1), Med("IBUPROFEN", "Inflam", 2));
        var first = Assert.Single(await Check(warfarin, ibuprofen));
        var second = Assert.Single(await Check(ibuprofen, warfarin));
        Assert.Equal(AlertKind.Interaction, first.Kind);
        Assert.Equal(first.Key, second.Key);
        Assert.Empty(await Check(warfarin));
    }

    [Fact]
    public async Task Each_ingredient_of_a_combination_is_checked()
    {
        KnownPair("Warfarin", "Ibuprofen");
        Assert.Single(await Check(Med("Warfarin", "Warin", 1), Med("Paracetamol + Ibuprofen", "Combi", 2)));
    }

    [Fact]
    public async Task Most_severe_alert_comes_first()
    {
        PatientHas(Sample.Item(description: "Warfarin"));
        KnownPair("Warfarin", "Omeprazole", AlertSeverity.Mild);
        Assert.Equal([AlertSeverity.Severe, AlertSeverity.Mild],
            (await Check(Med("Warfarin", "Warin", 1), Med("Omeprazole", "Seclo", 2))).Select(a => a.Severity));
    }
}
