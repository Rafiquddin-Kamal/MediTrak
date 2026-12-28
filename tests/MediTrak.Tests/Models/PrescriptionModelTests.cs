using System.Text;
using MediTrack.Web.Infrastructure;
using MediTrack.Web.Models;

namespace MediTrack.Tests.Models;

public class PrescriptionModelTests
{
    [Fact]
    public void Codes_are_different_and_survive_being_typed_differently()
    {
        var codes = Enumerable.Range(0, 500).Select(_ => Prescription.NewVerificationCode()).ToList();
        Assert.Equal(500, codes.Distinct().Count());
        Assert.All(codes, c =>
        {
            Assert.Equal(c, Prescription.NormalizeCode(c));
            Assert.Equal(c, Prescription.NormalizeCode(" " + c.Replace("-", " ").ToLowerInvariant() + " "));
        });
        Assert.Equal("", Prescription.NormalizeCode(null));
    }

    [Theory]
    [InlineData(0, 0, FillStatus.NotFilled), InlineData(5, 0, FillStatus.PartlyFilled)]
    [InlineData(10, 0, FillStatus.PartlyFilled), InlineData(10, 4, FillStatus.Filled)]
    public void Fill_status_follows_the_dispensed_units(int first, int second, FillStatus expected) =>
        Assert.Equal(expected, new Prescription
        {
            DispensedTotal = first + second,
            Items = [new PrescriptionItem { Quantity = 10, Dispensed = first }, new PrescriptionItem { Quantity = 4, Dispensed = second }]
        }.FillStatus);

    [Theory]
    [InlineData("Warfarin", " IBUPROFEN "), InlineData("ibuprofen", "warfarin")]
    public void Interaction_pair_has_one_fixed_order(string first, string second) =>
        Assert.Equal(("ibuprofen", "warfarin"), DrugInteraction.Pair(first, second));

    [Theory]
    [InlineData(PharmacyOrderStatus.Preparing, PharmacyOrderStatus.Ready, true), InlineData(PharmacyOrderStatus.Ready, PharmacyOrderStatus.Collected, true)]
    [InlineData(PharmacyOrderStatus.Ready, PharmacyOrderStatus.Cancelled, true), InlineData(PharmacyOrderStatus.Preparing, PharmacyOrderStatus.Collected, false)]
    [InlineData(PharmacyOrderStatus.Collected, PharmacyOrderStatus.Cancelled, false), InlineData(PharmacyOrderStatus.Cancelled, PharmacyOrderStatus.Ready, false)]
    public void Order_moves_only_forward(PharmacyOrderStatus from, PharmacyOrderStatus to, bool allowed) =>
        Assert.Equal(allowed, PharmacyOrder.CanMove(from, to));

    [Theory]
    [InlineData(true), InlineData(false)]
    public void Pdf_is_created_for_latest_and_replaced_versions(bool latest)
    {
        var pdf = new PrescriptionPdf(new ClinicTime("Asia/Dhaka")).Create(new Prescription
        {
            PatientName = "রহিম Pat", DoctorName = "Dr. One", VerificationCode = "ABCDE-23456", IsLatest = latest, CreatedAt = Sample.Now,
            Items = Enumerable.Range(1, 20).Select(i => new PrescriptionItem
            {
                BrandName = "Napa", GenericName = "Paracetamol", Strength = "500 mg", Dosage = new string('x', 100), Frequency = "1+0+1", DurationDays = 5, Quantity = i
            }).ToList()
        });
        Assert.Equal("%PDF", Encoding.ASCII.GetString(pdf, 0, 4));
    }
}
