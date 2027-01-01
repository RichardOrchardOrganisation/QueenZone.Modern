using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using QueenZone.Storage;
using QueenZone.Web;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;

namespace QueenZone.Web.Tests;

public sealed class SampleGalleryImageSeedHostedServiceTests
{
    [Fact]
    public async Task StartAsync_seeds_missing_sample_originals_once()
    {
        var gallery = new NullGalleryPhotoBlobService();
        await using var provider = CreateProvider(gallery);
        var service = new SampleGalleryImageSeedHostedService(
            provider.GetRequiredService<IServiceScopeFactory>(),
            NullLogger<SampleGalleryImageSeedHostedService>.Instance);

        await service.StartAsync(CancellationToken.None);
        await using (var first = await gallery.OpenReadAsync("brian-may", "img-101.jpg"))
        {
            Assert.NotNull(first);
            using var image = await Image.LoadAsync<Rgba32>(first);
            AssertQuadrant(image, image.Width / 4, image.Height / 4, new Rgba32(200, 40, 40));
            AssertQuadrant(image, image.Width * 3 / 4, image.Height / 4, new Rgba32(40, 80, 200));
            AssertQuadrant(image, image.Width / 4, image.Height * 3 / 4, new Rgba32(40, 180, 80));
            AssertQuadrant(image, image.Width * 3 / 4, image.Height * 3 / 4, new Rgba32(220, 180, 40));
        }

        await using (var zeroDims = await gallery.OpenReadAsync("brian-may", "img-103.jpg"))
        {
            Assert.NotNull(zeroDims);
            using var image = await Image.LoadAsync<Rgba32>(zeroDims);
            Assert.Equal(600, image.Width);
            Assert.Equal(400, image.Height);
        }

        await service.StartAsync(CancellationToken.None);
        await using var second = await gallery.OpenReadAsync("brian-may", "img-101.jpg");
        Assert.NotNull(second);
    }

    [Fact]
    public async Task StartAsync_resolves_scoped_gallery_blob_service_without_captive_dependency()
    {
        var gallery = new NullGalleryPhotoBlobService();
        var services = new ServiceCollection();
        services.AddScoped<IGalleryPhotoBlobService>(_ => gallery);
        services.AddSingleton<ILogger<SampleGalleryImageSeedHostedService>>(
            NullLogger<SampleGalleryImageSeedHostedService>.Instance);
        services.AddHostedService<SampleGalleryImageSeedHostedService>();
        await using var provider = services.BuildServiceProvider(new ServiceProviderOptions
        {
            ValidateOnBuild = true,
            ValidateScopes = true,
        });

        var hosted = Assert.Single(
            provider.GetServices<IHostedService>().OfType<SampleGalleryImageSeedHostedService>());
        await hosted.StartAsync(CancellationToken.None);

        await using var seeded = await gallery.OpenReadAsync("brian-may", "img-101.jpg");
        Assert.NotNull(seeded);
    }

    private static void AssertQuadrant(Image<Rgba32> image, int x, int y, Rgba32 expected)
    {
        var actual = image[x, y];
        // JPEG is lossy; compare interior pixels within the encoder's rounding tolerance.
        Assert.InRange((int)actual.R, expected.R - 3, expected.R + 3);
        Assert.InRange((int)actual.G, expected.G - 3, expected.G + 3);
        Assert.InRange((int)actual.B, expected.B - 3, expected.B + 3);
    }

    private static ServiceProvider CreateProvider(IGalleryPhotoBlobService gallery)
    {
        var services = new ServiceCollection();
        services.AddSingleton(gallery);
        return services.BuildServiceProvider();
    }
}
