using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.VisualStudio.TestPlatform.TestHost;
using System.Reflection;

namespace Cinemagic.Tests;

// A10: verificari pe tot codul, nu doar pe paginile mele
public class SecurityTests
{
    private static readonly Type[] Controllers = typeof(Program).Assembly.GetTypes()
        .Where(t => typeof(Controller).IsAssignableFrom(t) && !t.IsAbstract)
        .ToArray();

    [Fact]
    public void Every_POST_action_validates_the_antiforgery_token()
    {
        var missing = Controllers
            .SelectMany(c => c.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
                .Where(m => m.GetCustomAttributes<HttpPostAttribute>().Any())
                .Where(m => m.GetCustomAttribute<ValidateAntiForgeryTokenAttribute>() == null
                            && c.GetCustomAttribute<ValidateAntiForgeryTokenAttribute>() == null
                            && m.GetCustomAttribute<IgnoreAntiforgeryTokenAttribute>() == null) // webhook-ul Stripe
                .Select(m => $"{c.Name}.{m.Name}"))
            .ToList();

        Assert.True(missing.Count == 0, "POST without [ValidateAntiForgeryToken]: " + string.Join(", ", missing));
    }

    [Fact]
    public void Every_admin_controller_requires_the_Admin_role()
    {
        var adminControllers = Controllers.Where(c => c.Namespace == "Cinemagic.Controllers.Admin").ToList();
        Assert.NotEmpty(adminControllers);

        foreach (var c in adminControllers)
        {
            var authorize = c.GetCustomAttribute<AuthorizeAttribute>();
            Assert.True(authorize?.Roles == "Admin", $"{c.Name} is missing [Authorize(Roles = \"Admin\")]");
        }
    }
}