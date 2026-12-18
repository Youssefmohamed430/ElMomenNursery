using ElMomenNursery.Application.DTOs;
using ElMomenNursery.Application.Services;
using ElMomenNursery.Domain.Abstractions;
using ElMomenNursery.Domain.Entities;
using ElMomenNursery.Domain.Enums;
using ElMomenNursery.Infrastructure.Persistence;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

namespace ElMomenNursery.Tests;

public sealed class ClassroomServiceTests
{
    [Fact]
    public async Task Updating_child_classrooms_replaces_old_class_with_selected_class()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<NurseryDbContext>().UseSqlite(connection).Options;
        await using var db = new NurseryDbContext(options);
        await db.Database.EnsureCreatedAsync();
        var today = DateOnly.FromDateTime(DateTime.Today);
        var child = new Child { FullName = "طفل تجريبي", Address = "عنوان", EnrollmentDate = today, DateOfBirth = today.AddYears(-4),
            Gender = ChildGender.Girl, FatherName = "الأب", FatherPhone = "01000000000", MotherName = "الأم", MotherPhone = "01100000000" };
        var oldRoom = new Classroom { Name = "الفصل القديم" };
        var newRoom = new Classroom { Name = "الفصل الجديد" };
        db.AddRange(child, oldRoom, newRoom, new ChildClassEnrollment
        {
            Child = child, ChildId = child.Id, Classroom = oldRoom, ClassroomId = oldRoom.Id, StartDate = today.AddDays(-5)
        });
        await db.SaveChangesAsync();
        var service = new ClassroomService(new TestUnitOfWork(db), new TestPermissionService(), new TestSessionManager(null), NullLogger<ClassroomService>.Instance);

        var result = await service.SetChildClassroomsAsync(child.Id, [newRoom.Id], today);

        Assert.True(result.IsSuccess, result.Error?.Description);
        var assignments = await service.GetChildClassroomsAsync(child.Id);
        Assert.True(assignments.IsSuccess);
        Assert.Equal([newRoom.Id], assignments.Value);
        Assert.False(Assert.Single((await service.GetChildrenAsync(oldRoom.Id)).Value).IsAssigned);
        Assert.True(Assert.Single((await service.GetChildrenAsync(newRoom.Id)).Value).IsAssigned);
    }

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
