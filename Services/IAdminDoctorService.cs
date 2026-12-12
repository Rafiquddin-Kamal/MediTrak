using MediTrack.Web.Models.ViewModels;

namespace MediTrack.Web.Services;

public interface IAdminDoctorService
{
    Task CreateDoctorAsync(AdminDoctorCreateViewModel model);
}
