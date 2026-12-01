using AuditLog.BLL.Models;
using AuditLog.BLL.Services;
using AuditLog.DAL.Repositories;

namespace AuditLog.Tests;

public sealed class AuditEventRepositoryTests
{
    [Fact]
    public async Task InsertAsync_RejectsNullEventBeforeOpeningConnection()
    {
        var repository = CreateRepository();

        await Assert.ThrowsAsync<ArgumentNullException>(() =>
            repository.InsertAsync(null!));
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    public async Task InsertAsync_RejectsMissingAccountOwnershipBeforeOpeningConnection(
        string accountId)
    {
        var repository = CreateRepository();

        var exception = await Assert.ThrowsAsync<ArgumentException>(() =>
            repository.InsertAsync(new AuditEventData
            {
                AccountId = accountId
            }));

        Assert.Equal("auditEvent", exception.ParamName);
        Assert.Contains("AccountId is required.", exception.Message);
    }

    private static AuditEventRepository CreateRepository() =>
        new(
            "not a valid connection string",
            new AuditHashingService());
}
