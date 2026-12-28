using System.Reflection;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc.Routing;
using OCS.Api.Authorization;
using OCS.Api.Controllers;

namespace OCS.Api.IntegrationTests;

public sealed class PermissionConfigurationTests
{
    [Fact]
    public void CatalogHasUniqueCodesAndStableIds()
    {
        Assert.Equal(PermissionCatalog.All.Count, PermissionCatalog.All.Select(item => item.Code).Distinct().Count());
        Assert.Equal(PermissionCatalog.All.Count, PermissionCatalog.All.Select(item => PermissionCatalog.IdFor(item.Number)).Distinct().Count());
        Assert.All(PermissionCatalog.All, item => Assert.True(PermissionCatalog.KnownCodes.Contains(item.Code)));
    }

    [Fact]
    public void StaffCanOfferProductsWithoutInventoryApprovalPermission()
    {
        Assert.Contains(PermissionCatalog.ProductsOffer, PermissionCatalog.DefaultsFor("Staff"));
        Assert.DoesNotContain(PermissionCatalog.ProductsApprove, PermissionCatalog.DefaultsFor("Staff"));
    }

    [Fact]
    public void AdminRightsAreReservedAndStaffCannotGainAccountManagement()
    {
        Assert.Equal(17, PermissionCatalog.RequiredAdminCodes.Count);
        Assert.Contains(PermissionCatalog.ScreenPos, PermissionCatalog.DefaultsFor("Manager"));
        Assert.Contains(PermissionCatalog.ScreenAccounts, PermissionCatalog.DefaultsFor("Manager"));
        Assert.Contains(PermissionCatalog.AccountsRead, PermissionCatalog.DefaultsFor("Manager"));
        Assert.Contains(PermissionCatalog.ScreenPos, PermissionCatalog.DefaultsFor("Staff"));
        Assert.All(PermissionCatalog.RequiredAdminCodes, code => Assert.True(PermissionCatalog.CanAssign("Admin", code)));
        Assert.False(PermissionCatalog.CanAssign("Admin", PermissionCatalog.AppointmentsCreate));
        Assert.False(PermissionCatalog.CanAssign("Manager", PermissionCatalog.ManagePermissions));
        Assert.False(PermissionCatalog.CanAssign("Staff", PermissionCatalog.ScreenAccounts));
        Assert.False(PermissionCatalog.CanAssign("Staff", PermissionCatalog.AccountsRoles));
        Assert.False(PermissionCatalog.CanAssign("Customer", PermissionCatalog.ScreenPos));
        Assert.True(PermissionCatalog.CanAssign("Customer", PermissionCatalog.AppointmentsCreate));
    }

    [Fact]
    public void SeededRolePermissionsAreWithinEachRolesAssignmentBoundary()
    {
        foreach (var (roleCode, codes) in PermissionCatalog.DefaultRolePermissions)
        {
            Assert.NotEmpty(codes);
            Assert.All(codes, code => Assert.True(PermissionCatalog.CanAssign(roleCode, code)));
        }

        Assert.Contains(PermissionCatalog.ScreenPos, PermissionCatalog.DefaultsFor("Manager"));
        Assert.Contains(PermissionCatalog.ScreenAccounts, PermissionCatalog.DefaultsFor("Manager"));
        Assert.Contains(PermissionCatalog.AccountsRead, PermissionCatalog.DefaultsFor("Manager"));
        Assert.DoesNotContain(PermissionCatalog.ScreenAccounts, PermissionCatalog.DefaultsFor("Staff"));
    }

    [Fact]
    public void ManagedAccountActionsRequireFunctionPermissions()
    {
        var actions = typeof(AccountsController).GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
            .Where(method => method.GetCustomAttributes<HttpMethodAttribute>().Any())
            .ToArray();

        Assert.NotEmpty(actions);
        Assert.All(actions, action => Assert.Contains(action.GetCustomAttributes<AuthorizeAttribute>(),
            attribute => attribute.Policy is not null && PermissionCatalog.KnownCodes.Contains(attribute.Policy)));
    }

    [Fact]
    public void SettlementsReadEndpointsAllowStaffWithPermissionWhileManageEndpointsStayAdminAndManagerOnly()
    {
        Assert.True(PermissionCatalog.CanAssign("Staff", PermissionCatalog.SettlementsRead));
        Assert.True(PermissionCatalog.CanAssign("Staff", PermissionCatalog.SettlementsCreate));
        Assert.False(PermissionCatalog.CanAssign("Staff", PermissionCatalog.SettlementsManage));
        Assert.Contains(PermissionCatalog.SettlementsRead, PermissionCatalog.DefaultsFor("Staff"));
        Assert.Contains(PermissionCatalog.SettlementsCreate, PermissionCatalog.DefaultsFor("Staff"));
        Assert.DoesNotContain(PermissionCatalog.SettlementsManage, PermissionCatalog.DefaultsFor("Staff"));
        Assert.Contains(PermissionCatalog.SettlementsCreate, PermissionCatalog.DefaultsFor("Manager"));
        Assert.Contains(PermissionCatalog.SettlementsCreate, PermissionCatalog.DefaultsFor("Admin"));

        var controllerRoles = typeof(SettlementsController)
            .GetCustomAttributes<AuthorizeAttribute>(inherit: true)
            .Select(attribute => attribute.Roles)
            .Where(roles => !string.IsNullOrWhiteSpace(roles))
            .ToArray();
        Assert.Contains("Admin,Manager,Staff", controllerRoles);

        var actions = typeof(SettlementsController)
            .GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
            .Where(method => method.GetCustomAttributes<HttpMethodAttribute>().Any())
            .ToArray();

        Assert.NotEmpty(actions);
        foreach (var action in actions)
        {
            var attributes = action.GetCustomAttributes<AuthorizeAttribute>(inherit: true).ToArray();
            if (action.Name == nameof(SettlementsController.CreatePayout))
            {
                Assert.Equal(PermissionCatalog.SettlementsCreate, Assert.Single(attributes).Policy);
                continue;
            }
            var isRead = attributes.Any(a => a.Policy == PermissionCatalog.SettlementsRead);
            var isManage = attributes.Any(a => a.Policy == PermissionCatalog.SettlementsManage);
            Assert.True(isRead ^ isManage, $"Action {action.Name} should declare either SettlementsRead or SettlementsManage.");
            if (isRead)
            {
                Assert.DoesNotContain(attributes, a => a.Roles == "Admin,Manager");
            }
            else
            {
                Assert.Contains(attributes, a => a.Roles == "Admin,Manager");
            }
        }
    }
}
