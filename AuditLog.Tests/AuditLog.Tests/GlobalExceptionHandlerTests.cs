using System.Text.Json;
using AuditLog.API.Errors;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging.Abstractions;

namespace AuditLog.Tests;

public sealed class GlobalExceptionHandlerTests
{
    [Theory]
    [InlineData(typeof(ArgumentException), 400, "Validation failed",
        "The request is invalid.")]
    [InlineData(typeof(KeyNotFoundException), 404, "Not found",
        "The requested resource was not found.")]
    [InlineData(typeof(InvalidOperationException), 500,
        "Internal server error", "An unexpected error occurred.")]
    public async Task TryHandleAsync_ReturnsSanitizedProblemResponse(
        Type exceptionType,
        int expectedStatus,
        string expectedTitle,
        string expectedDetail)
    {
        var exception = (Exception)Activator.CreateInstance(
            exceptionType,
            "sensitive internal exception message")!;
        var context = new DefaultHttpContext();
        await using var responseBody = new MemoryStream();
        context.Response.Body = responseBody;
        var handler = new GlobalExceptionHandler(
            NullLogger<GlobalExceptionHandler>.Instance);

        var handled = await handler.TryHandleAsync(
            context,
            exception,
            CancellationToken.None);

        Assert.True(handled);
        Assert.Equal(expectedStatus, context.Response.StatusCode);
        Assert.Equal("application/problem+json", context.Response.ContentType);

        responseBody.Position = 0;
        using var document = await JsonDocument.ParseAsync(responseBody);
        var problem = document.RootElement;
        Assert.Equal(expectedStatus, problem.GetProperty("status").GetInt32());
        Assert.Equal(expectedTitle, problem.GetProperty("title").GetString());
        Assert.Equal(expectedDetail, problem.GetProperty("detail").GetString());
        Assert.DoesNotContain(
            "sensitive internal exception message",
            problem.GetRawText(),
            StringComparison.Ordinal);
    }
}
