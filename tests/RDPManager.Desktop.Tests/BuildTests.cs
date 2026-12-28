using Xunit;

namespace RDPManager.Desktop.Tests;

public sealed class BuildTests
{
    /// <summary>
    /// After a XAML error the next incremental build "succeeds" with an app that can't start, and every UI test disappears
    /// from the run instead of failing. A plain test, so it still runs then: rebuild with --no-incremental to see the error.
    /// </summary>
    [Fact]
    public void TheXamlIsCompiledIntoTheApp() =>
        Assert.Contains(typeof(App).Assembly.GetTypes(), t => t.FullName == "CompiledAvaloniaXaml.!XamlLoader");
}
