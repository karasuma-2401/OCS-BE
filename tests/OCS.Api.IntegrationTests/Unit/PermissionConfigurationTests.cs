using System.Reflection;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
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
    public void CoreAdminRightsAlwaysApplyToAdminAndToNobodyElse()
    {
        Assert.Equal(16, PermissionCatalog.RequiredAdminCodes.Count);
        Assert.Equal(PermissionCatalog.RequiredAdminCodes.Order(), PermissionCatalog.Effective([], isAdmin: true).Order());
        Assert.Equal([PermissionCatalog.ScreenPos], PermissionCatalog.Effective([PermissionCatalog.ScreenPos], isAdmin: false));
        Assert.Contains(PermissionCatalog.ScreenPos, PermissionCatalog.DefaultsFor("Manager"));
        Assert.Contains(PermissionCatalog.ScreenAccounts, PermissionCatalog.DefaultsFor("Manager"));
        Assert.Contains(PermissionCatalog.AccountsRead, PermissionCatalog.DefaultsFor("Manager"));
        Assert.Contains(PermissionCatalog.ScreenPos, PermissionCatalog.DefaultsFor("Staff"));
        Assert.DoesNotContain(PermissionCatalog.AuditLogsRead, PermissionCatalog.DefaultsFor("Manager"));
        Assert.DoesNotContain(PermissionCatalog.ManagePermissions, PermissionCatalog.DefaultsFor("Manager"));
    }

    [Fact]
    public void SeededRolePermissionsAreKnownAndUnique()
    {
        foreach (var (_, codes) in PermissionCatalog.DefaultRolePermissions)
        {
            Assert.NotEmpty(codes);
            Assert.All(codes, code => Assert.Contains(code, PermissionCatalog.KnownCodes));
            Assert.Equal(codes.Count, codes.Distinct().Count());
        }

        Assert.Contains(PermissionCatalog.ScreenPos, PermissionCatalog.DefaultsFor("Manager"));
        Assert.Contains(PermissionCatalog.ScreenAccounts, PermissionCatalog.DefaultsFor("Manager"));
        Assert.Contains(PermissionCatalog.AccountsRead, PermissionCatalog.DefaultsFor("Manager"));
        Assert.DoesNotContain(PermissionCatalog.ScreenAccounts, PermissionCatalog.DefaultsFor("Staff"));
    }

    [Fact]
    public void EndpointsAreOpenedByPermissionsAndOnlyCustomerSelfServiceNamesARole()
    {
        var roleLocks = typeof(AccountsController).Assembly.GetTypes()
            .Where(type => typeof(ControllerBase).IsAssignableFrom(type))
            .SelectMany(type => type.GetCustomAttributes<AuthorizeAttribute>()
                .Concat(type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
                    .SelectMany(method => method.GetCustomAttributes<AuthorizeAttribute>())))
            .Select(attribute => attribute.Roles).Where(roles => roles is not null).Distinct();

        Assert.Equal(["Customer"], roleLocks);
    }

    [Theory]
    [InlineData("Quản lý kho", "QuanLyKho")]
    [InlineData("Kế toán đối soát (ca 2)", "KeToanDoiSoatCa2")]
    [InlineData("Đội trưởng", "DoiTruong")]
    [InlineData("  ***  ", "")]
    public void RoleCodeIsBuiltFromTheVietnameseName(string name, string expected) =>
        Assert.Equal(expected, RoleCode.FromName(name));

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
    public void SettlementsActionsDeclareExactlyOneSettlementPermission()
    {
        Assert.Contains(PermissionCatalog.SettlementsRead, PermissionCatalog.DefaultsFor("Staff"));
        Assert.Contains(PermissionCatalog.SettlementsCreate, PermissionCatalog.DefaultsFor("Staff"));
        Assert.DoesNotContain(PermissionCatalog.SettlementsManage, PermissionCatalog.DefaultsFor("Staff"));
        Assert.Contains(PermissionCatalog.SettlementsCreate, PermissionCatalog.DefaultsFor("Manager"));
        Assert.Contains(PermissionCatalog.SettlementsCreate, PermissionCatalog.DefaultsFor("Admin"));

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
        }
    }
}
