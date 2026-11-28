using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using RoomMate.Domain.Settings;
using RoomMate.Tests.Infrastructure;

namespace RoomMate.Tests;

/// <summary>Cấu hình thanh toán SePay và gói đẩy tin được đọc đúng từ appsettings (FR-BOOST-01, BR-90, BR-93).</summary>
public sealed class PaymentConfigurationTests(ApiFactory api) : ApiTestBase(api)
{
    [Fact]
    public void Boost_packages_come_from_configuration_with_demo_prices()
    {
        var packages = Api.Services.GetRequiredService<IOptions<List<BoostPackageOption>>>().Value;

        Assert.Equal(
            [("BOOST_3D", (short)3, 2000L), ("BOOST_7D", (short)7, 5000L), ("BOOST_15D", (short)15, 10000L)],
            packages.Select(p => (p.Code, p.DurationDays, p.Price)).ToList());
    }

    [Fact]
    public void SePay_defaults_match_the_srs()
    {
        var sePay = Api.Services.GetRequiredService<IOptions<SePaySettings>>().Value;

        Assert.Equal(15, sePay.OrderExpiryMinutes);
        Assert.Equal("RM", sePay.OrderCodePrefix);
        Assert.Equal("https://qr.sepay.vn/img", sePay.QrImageBaseUrl);
    }
}
