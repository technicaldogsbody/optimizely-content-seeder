using TechnicalDogsbody.Optimizely.ContentSeeder.Definitions;
using TechnicalDogsbody.Optimizely.ContentSeeder.Orchestration;
using Xunit;

namespace TechnicalDogsbody.Optimizely.ContentSeeder.Connector12.Tests;

public class SeedFailureTests
{
    private sealed class SamplePage
    {
        public string? Title { get; set; }

        public string Image
        {
            get => throw new InvalidCastException("Unable to cast object of type 'Block' to type 'ContentReference'.");
            set { }
        }
    }

    [Fact]
    public void Describe_NamesTheDefinitionLineAndTheFailingProperty()
    {
        var source = new SourceLocation(@"C:\Seeds\DemoSeedDefinition.cs", 468);

        var failure = SeedFailure.Describe(
            "Page 'SamplePage' (copy 1 of 3)", "demo", source, typeof(SamplePage), new SamplePage(),
            new InvalidCastException("Unable to cast object of type 'Block' to type 'ContentReference'."));

        Assert.Contains("Page 'SamplePage' (copy 1 of 3) in seed definition 'demo' failed.", failure.Message);
        Assert.Contains(@"C:\Seeds\DemoSeedDefinition.cs:468", failure.Message);
        Assert.Contains("Property 'Image' is declared as String", failure.Message);
        Assert.IsType<InvalidCastException>(failure.InnerException);
    }

    [Fact]
    public async Task RunAsync_WrapsAFailure_ButNotACancellation()
    {
        var source = new SourceLocation("Seed.cs", 12);

        var failure = await Assert.ThrowsAsync<SeedFailedException>(() => SeedFailure.RunAsync(
            "Block 'hero'", "demo", source, typeof(SamplePage), () => throw new InvalidOperationException("boom")));
        Assert.Contains("Seed.cs:12", failure.Message);
        Assert.Contains("boom", failure.Message);

        await Assert.ThrowsAsync<OperationCanceledException>(() => SeedFailure.RunAsync(
            "Block 'hero'", "demo", source, typeof(SamplePage), () => throw new OperationCanceledException()));
    }
}
