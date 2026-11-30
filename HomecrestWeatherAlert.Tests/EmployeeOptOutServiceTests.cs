using HomecrestWeatherAlert.Data;
using HomecrestWeatherAlert.Models;
using HomecrestWeatherAlert.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

namespace HomecrestWeatherAlert.Tests;

public class EmployeeOptOutServiceTests
{
    [Fact]
    public async Task ApplyOptOut_sets_inactive_and_OptedOutAt()
    {
        await using var db = CreateDb();
        db.Employees.Add(new Employee
        {
            Name = "Pat",
            Phone = "(555) 222-3333",
            PhoneE164 = "+15552223333",
            IsActive = true
        });
        await db.SaveChangesAsync();

        var service = new EmployeeOptOutService(db, NullLogger<EmployeeOptOutService>.Instance);
        var id = await service.ApplyOptOutAsync("+1 555 222 3333");

        Assert.NotNull(id);
        var employee = await db.Employees.SingleAsync();
        Assert.False(employee.IsActive);
        Assert.NotNull(employee.OptedOutAt);
        Assert.True(employee.OptedOutAt <= DateTimeOffset.UtcNow.AddMinutes(1));
    }

    [Fact]
    public async Task ApplyOptOut_returns_null_when_no_match()
    {
        await using var db = CreateDb();
        var service = new EmployeeOptOutService(db, NullLogger<EmployeeOptOutService>.Instance);
        var id = await service.ApplyOptOutAsync("+15559998888");
        Assert.Null(id);
    }

    [Fact]
    public async Task ApplyOptIn_creates_employee_when_missing()
    {
        await using var db = CreateDb();
        var service = new EmployeeOptOutService(db, NullLogger<EmployeeOptOutService>.Instance);

        var id = await service.ApplyOptInAsync("+1 555 777 8888");

        Assert.NotNull(id);
        var employee = await db.Employees.SingleAsync();
        Assert.Equal(EmployeeOptOutService.AddedViaSmsName, employee.Name);
        Assert.Equal("+15557778888", employee.PhoneE164);
        Assert.Equal("+15557778888", employee.Phone);
        Assert.True(employee.IsActive);
        Assert.Null(employee.OptedOutAt);
    }

    [Fact]
    public async Task ApplyOptIn_reactivates_existing_without_adding_duplicate()
    {
        await using var db = CreateDb();
        db.Employees.Add(new Employee
        {
            Name = "Pat Real",
            Phone = "5552223333",
            PhoneE164 = "+15552223333",
            IsActive = false,
            OptedOutAt = DateTimeOffset.UtcNow.AddDays(-1)
        });
        await db.SaveChangesAsync();
        var existingId = (await db.Employees.SingleAsync()).Id;

        var service = new EmployeeOptOutService(db, NullLogger<EmployeeOptOutService>.Instance);
        var id = await service.ApplyOptInAsync("+15552223333");

        Assert.Equal(existingId, id);
        Assert.Equal(1, await db.Employees.CountAsync());
        var employee = await db.Employees.SingleAsync();
        Assert.Equal("Pat Real", employee.Name);
        Assert.True(employee.IsActive);
        Assert.Null(employee.OptedOutAt);
    }

    [Fact]
    public async Task ApplyOptIn_on_already_active_does_not_create_second_row()
    {
        await using var db = CreateDb();
        db.Employees.Add(new Employee
        {
            Name = "Already Active",
            Phone = "+15556667777",
            PhoneE164 = "+15556667777",
            IsActive = true
        });
        await db.SaveChangesAsync();

        var service = new EmployeeOptOutService(db, NullLogger<EmployeeOptOutService>.Instance);
        await service.ApplyOptInAsync("+15556667777");

        Assert.Equal(1, await db.Employees.CountAsync());
        var employee = await db.Employees.SingleAsync();
        Assert.Equal("Already Active", employee.Name);
        Assert.True(employee.IsActive);
        Assert.Null(employee.OptedOutAt);
    }

    [Fact]
    public async Task ApplyOptIn_sets_placeholder_name_when_blank()
    {
        await using var db = CreateDb();
        db.Employees.Add(new Employee
        {
            Name = "   ",
            Phone = "+15554445555",
            PhoneE164 = "+15554445555",
            IsActive = false,
            OptedOutAt = DateTimeOffset.UtcNow.AddHours(-2)
        });
        await db.SaveChangesAsync();

        var service = new EmployeeOptOutService(db, NullLogger<EmployeeOptOutService>.Instance);
        await service.ApplyOptInAsync("+15554445555");

        var employee = await db.Employees.SingleAsync();
        Assert.Equal(EmployeeOptOutService.AddedViaSmsName, employee.Name);
        Assert.True(employee.IsActive);
        Assert.Null(employee.OptedOutAt);
    }

    private static ApplicationDbContext CreateDb()
    {
        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseSqlite($"DataSource=optout-{Guid.NewGuid():N}.db")
            .Options;
        var db = new ApplicationDbContext(options);
        db.Database.EnsureCreated();
        return db;
    }
}
