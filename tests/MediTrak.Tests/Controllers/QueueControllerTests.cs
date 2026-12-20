using System.Reflection;
using MediTrack.Web.Controllers;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace MediTrack.Tests.Controllers;

public sealed class QueueControllerTests
{
    [Fact]
    public void Controller_is_restricted_to_the_three_queue_roles()
    {
        var authorize = typeof(QueueController).GetCustomAttributes(typeof(AuthorizeAttribute), true)
            .Cast<AuthorizeAttribute>().Single();
        Assert.Equal("Receptionist,Doctor,Patient", authorize.Roles);
    }

    [Theory]
    [InlineData(nameof(QueueController.CheckIn), typeof(string), typeof(bool))]
    [InlineData(nameof(QueueController.CallNext))]
    [InlineData(nameof(QueueController.Complete), typeof(string))]
    [InlineData(nameof(QueueController.Emergency), typeof(string), typeof(bool), typeof(string))]
    public void Mutating_actions_require_antiforgery(string action, params Type[] parameterTypes)
    {
        var method = typeof(QueueController).GetMethod(action, parameterTypes);
        Assert.NotNull(method);
        Assert.NotNull(method!.GetCustomAttributes(typeof(HttpPostAttribute), true).SingleOrDefault());
        Assert.NotNull(method.GetCustomAttributes(typeof(ValidateAntiForgeryTokenAttribute), true).SingleOrDefault());
    }

    [Fact]
    public void Patient_status_endpoint_is_get_only_and_patient_authorized()
    {
        var method = typeof(QueueController).GetMethod(nameof(QueueController.Status), Type.EmptyTypes);
        Assert.NotNull(method);
        Assert.NotNull(method!.GetCustomAttributes(typeof(HttpGetAttribute), true).SingleOrDefault());
        var authorize = method.GetCustomAttributes(typeof(AuthorizeAttribute), true)
            .Cast<AuthorizeAttribute>().Single();
        Assert.Equal("Patient", authorize.Roles);
    }
}
