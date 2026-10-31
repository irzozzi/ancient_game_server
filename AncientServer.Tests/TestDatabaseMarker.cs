namespace AncientServer.Tests;

internal static class TestDatabaseMarker
{
    public const string Expected = "Ancient Game isolated integration test database (S12). Never use for development or production.";
    public static void Require(string? comment)
    {
        if (!string.Equals(comment, Expected, StringComparison.Ordinal))
            throw new InvalidOperationException("Database is not externally marked as an isolated test database; refusing migrations and reset.");
    }
}

public sealed class TestDatabaseMarkerTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("development")]
    public void UnmarkedDatabase_IsRejected(string? value) =>
        Assert.Throws<InvalidOperationException>(() => TestDatabaseMarker.Require(value));

    [Fact]
    public void ExplicitTestMarker_IsAccepted() => TestDatabaseMarker.Require(TestDatabaseMarker.Expected);
}
