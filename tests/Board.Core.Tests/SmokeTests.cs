using Board.App;
using Board.Core;

namespace Board.Core.Tests;

public class SmokeTests
{
    [Fact]
    public void ProductName_IsSet()
    {
        Assert.False(string.IsNullOrWhiteSpace(BoardInfo.ProductName));
    }

    [Fact]
    public void Version_IsSemverLike()
    {
        Assert.Matches(@"^\d+\.\d+\.\d+", Program.GetVersion());
    }
}
