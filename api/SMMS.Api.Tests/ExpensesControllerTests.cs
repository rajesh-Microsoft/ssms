using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using SMMS.Api.Controllers;
using SMMS.Api.Data;
using SMMS.Api.Dtos;
using SMMS.Api.Models;
using SMMS.Api.Services;
using Xunit;

namespace SMMS.Api.Tests;

/// <summary>
/// Covers the "common expense" flag: a cost one society pays that is shared with others and
/// needs to be found again at month end for a manual reconciliation. The flag is purely
/// informational — it never changes how the expense is booked in this society's own ledger.
/// </summary>
public class ExpensesControllerTests : IDisposable
{
    private readonly List<SqliteConnection> _connections = [];

    private SmmsDbContext NewSociety()
    {
        var connection = new SqliteConnection("DataSource=:memory:");
        connection.Open();
        _connections.Add(connection);
        var options = new DbContextOptionsBuilder<SmmsDbContext>().UseSqlite(connection).Options;
        var db = new SmmsDbContext(options);
        db.Database.EnsureCreated();
        return db;
    }

    public void Dispose()
    {
        foreach (var c in _connections) c.Dispose();
        GC.SuppressFinalize(this);
    }

    private static ExpensesController ControllerFor(SmmsDbContext db, ClaimsPrincipal user)
    {
        var accessor = new HttpContextAccessor { HttpContext = new DefaultHttpContext { User = user } };
        return new ExpensesController(db, null!, new AuditService(db, accessor))
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = user } }
        };
    }

    private static ClaimsPrincipal Admin() =>
        new(new ClaimsIdentity([new Claim(ClaimTypes.Name, "admin"), new Claim(ClaimTypes.Role, Roles.Admin)], "test"));

    private static ExpenseUpsertRequest Request(bool isCommon = false) => new(
        new DateTime(2026, 3, 5), "Maintenance", "Shared gate security guard", null, 5000m, "Cash",
        3, 2026, null, isCommon);

    [Fact]
    public async Task Create_WithIsCommonTrue_PersistsAndReturnsFlag()
    {
        using var db = NewSociety();
        var c = ControllerFor(db, Admin());

        var result = await c.Create(Request(isCommon: true));

        var dto = (ExpenseDto)((CreatedAtActionResult)result.Result!).Value!;
        Assert.True(dto.IsCommon);
        Assert.True((await db.Expenses.FindAsync(dto.Id))!.IsCommon);
    }

    [Fact]
    public async Task Create_WithoutIsCommon_DefaultsToFalse()
    {
        using var db = NewSociety();
        var c = ControllerFor(db, Admin());

        var result = await c.Create(Request());

        var dto = (ExpenseDto)((CreatedAtActionResult)result.Result!).Value!;
        Assert.False(dto.IsCommon);
    }

    [Fact]
    public async Task GetAll_FilterByIsCommon_ReturnsOnlyMatchingExpenses()
    {
        using var db = NewSociety();
        var c = ControllerFor(db, Admin());
        await c.Create(Request(isCommon: true));
        await c.Create(Request(isCommon: false));

        var result = await c.GetAll(year: null, month: null, isCommon: true);
        var onlyCommon = ((IEnumerable<ExpenseDto>)((OkObjectResult)result.Result!).Value!).ToList();

        Assert.Single(onlyCommon);
        Assert.True(onlyCommon[0].IsCommon);
    }

    [Fact]
    public async Task Update_CanToggleIsCommonOnAnExistingExpense()
    {
        using var db = NewSociety();
        var c = ControllerFor(db, Admin());
        var created = (ExpenseDto)((CreatedAtActionResult)(await c.Create(Request())).Result!).Value!;

        await c.Update(created.Id, Request(isCommon: true));

        Assert.True((await db.Expenses.FindAsync(created.Id))!.IsCommon);
    }
}
