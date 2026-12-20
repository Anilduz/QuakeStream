using Microsoft.Extensions.Configuration;
using QuakeStream.Web.Services;

namespace QuakeStream.Web.Tests;

public class LocalSettingsTests
{
    [Theory]
    [InlineData("\"Admin\": { \"Username\": \"a\", \"Password\": \"b\" }")]
    [InlineData("{ \"Map\": { \"Key\": \"x\" } \"Admin\": { } }")]
    [InlineData("[1, 2]")]
    public void Invalid_file_is_skipped_instead_of_failing_startup(string content)
    {
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            File.WriteAllText(Path.Combine(dir.FullName, LocalSettings.FileName), content);
            var builder = new ConfigurationBuilder();

            var problem = LocalSettings.Add(builder, dir.FullName);

            Assert.NotNull(problem);
            Assert.Null(builder.Build()["Admin:Username"]);
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    [Fact]
    public void Valid_file_is_loaded()
    {
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            File.WriteAllText(Path.Combine(dir.FullName, LocalSettings.FileName),
                "{ \"Admin\": { \"Username\": \"a\", \"Password\": \"b\" }, }");
            var builder = new ConfigurationBuilder();

            Assert.Null(LocalSettings.Add(builder, dir.FullName));
            Assert.Equal("a", builder.Build()["Admin:Username"]);
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }
}
