namespace MediTrack.Web.Models.ViewModels;

public class FillLineForm
{
    public string PrescribedMedicineId { get; set; } = string.Empty;
    public string? MedicineId { get; set; }
    public int? Quantity { get; set; }
}

public class FillFormViewModel
{
    public string Code { get; set; } = string.Empty;
    public List<FillLineForm> Lines { get; set; } = [];

    // Display only; filled by the controller.
    public Services.FillOverview? Overview { get; set; }
}

public record OrderRow(string Id, string CreatedAt, string PatientName, string PharmacyName, PharmacyOrderStatus Status, IReadOnlyList<OrderItem> Items);

public record OrderListViewModel(string PharmacyName, IReadOnlyList<OrderRow> Orders);
