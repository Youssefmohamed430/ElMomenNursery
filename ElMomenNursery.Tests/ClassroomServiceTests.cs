using ElMomenNursery.Application.DTOs;
using ElMomenNursery.Application.Services;
using ElMomenNursery.Domain.Abstractions;
using ElMomenNursery.Infrastructure.Persistence;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

namespace ElMomenNursery.Tests;

public sealed class ClassroomServiceTests
{
    [Fact]
    public async Task Read_operations_accept_view_permission_but_mutations_require_manage()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<NurseryDbContext>().UseSqlite(connection).Options;
        await using var db = new NurseryDbContext(options);
        await db.Database.EnsureCreatedAsync();
        var readOnly = new ClassroomService(new TestUnitOfWork(db), new TestPermissionService("Classes.Manage", "Students.View", "Students.Create", "Students.Edit"),
            new TestSessionManager(null), NullLogger<ClassroomService>.Instance);

        Assert.True((await readOnly.GetClassroomsAsync()).IsSuccess);
        Assert.True((await readOnly.GetTeachersAsync()).IsSuccess);
        Assert.Equal(ClassroomErrors.PermissionDenied, (await readOnly.SaveClassroomAsync(null, "فصل", Guid.NewGuid())).Error);
        var denied = new ClassroomService(new TestUnitOfWork(db), new TestPermissionService("Classes.View", "Classes.Manage", "Students.View", "Students.Create", "Students.Edit"),
            new TestSessionManager(null), NullLogger<ClassroomService>.Instance);
        Assert.Equal(ClassroomErrors.PermissionDenied, (await denied.GetClassroomsAsync()).Error);
        Assert.Equal(ClassroomErrors.PermissionDenied, (await denied.GetTeachersAsync()).Error);
        Assert.Equal(ClassroomErrors.PermissionDenied, (await denied.DeleteClassroomAsync(Guid.NewGuid())).Error);
        Assert.Equal(ClassroomErrors.PermissionDenied, (await denied.GetChildrenAsync(Guid.NewGuid())).Error);
        Assert.Equal(ClassroomErrors.PermissionDenied, (await denied.AssignChildrenAsync(Guid.NewGuid(), Array.Empty<Guid>())).Error);
        Assert.Equal(ClassroomErrors.PermissionDenied, (await denied.GetChildClassroomAsync(Guid.NewGuid())).Error);
        Assert.Equal(ClassroomErrors.PermissionDenied, (await denied.AssignChildAsync(Guid.NewGuid(), null, DateOnly.FromDateTime(DateTime.Today))).Error);
    }
}
