namespace EnviroWatch.Environmental.Api.Tests;

public class SmokeTests
{
    [Fact]
    public void Program_type_is_reachable()
    {
        Assert.NotNull(typeof(Program));
    }
}
