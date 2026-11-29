using System.Net;
using Microsoft.Extensions.DependencyInjection;
using RoomMate.Application.ServiceInterfaces;
using RoomMate.Domain.Exceptions;
using RoomMate.Tests.Infrastructure;

namespace RoomMate.Tests;

public sealed class WardSyncTests(ApiFactory api) : ApiTestBase(api)
{
    // Mỗi test dùng một dải mã riêng; database test dùng chung cho cả lần chạy.
    private static int nextBase = Random.Shared.Next(100, 500) * 1000;
    private readonly int b = Interlocked.Add(ref nextBase, 1000);

    [Fact]
    public async Task First_sync_imports_the_catalog_with_official_codes_and_is_idempotent()
    {
        await RetireEverything();
        Api.Divisions.Snapshot = Snapshot(
            [new(1, "Thành phố Hà Nội", "thành phố trung ương"), new(4, "Tỉnh Cao Bằng", "tỉnh")],
            [new(b + 4, "Phường Ba Đình", "phường", 1), new(b + 8, "Xã Sóc Sơn", "xã", 1), new(b + 9, "Đặc khu Thử", "đặc khu", 4)]);

        var first = await Sync();
        Assert.Equal((2, 3, 3, 0, 0), (first.Provinces, first.ActiveWards, first.Added, first.Updated, first.Retired));

        var provinces = await Json(await Client.GetAsync("/api/locations/provinces"));
        Assert.Contains(provinces.EnumerateArray(), p => p.GetProperty("code").GetString() == "01" && p.GetProperty("kind").GetString() == "City");
        var wards = await Json(await Client.GetAsync("/api/locations/provinces/04/wards"));
        var ward = Assert.Single(wards.EnumerateArray());
        Assert.Equal(((b + 9).ToString("D5"), "SpecialZone"), (ward.GetProperty("code").GetString(), ward.GetProperty("kind").GetString()));

        var again = await Sync();
        Assert.Equal((0, 0, 0, 0), (again.Added, again.Updated, again.Reactivated, again.Retired));
    }

    [Fact]
    public async Task A_merger_retires_old_wards_points_them_to_their_successor_and_keeps_old_addresses()
    {
        await RetireEverything();
        Api.Divisions.Snapshot = Snapshot(
            [new(74, "Tỉnh Bình Dương", "tỉnh"), new(79, "Thành phố Hồ Chí Minh", "thành phố trung ương")],
            [new(b + 1, "Phường Phú Cường", "phường", 74), new(b + 2, "Phường Hiệp Thành", "phường", 74), new(b + 3, "Phường Bến Thành", "phường", 79), new(b + 4, "Phường Tân Định", "phường", 79)]);
        await Sync();
        var phuCuong = await WardId(b + 1);
        var hiepThanh = await WardId(b + 2);

        var token = AccessOf(await CreateVerifiedAccount(NewEmail(), NewPhone(), "Landlord"));
        var property = await Json(await Post("/api/landlord/properties", PropertyBody(hiepThanh), accessToken: token));
        var propertyId = property.GetProperty("id").GetString();

        // Bình Dương nhập vào TP.HCM: Phú Cường giữ mã nhưng đổi tên thành Thủ Dầu Một, Hiệp Thành nhập vào Thủ Dầu Một.
        Api.Divisions.Snapshot = Snapshot(
            [new(79, "Thành phố Hồ Chí Minh", "thành phố trung ương")],
            [new(b + 1, "Phường Thủ Dầu Một", "phường", 79), new(b + 3, "Phường Bến Thành", "phường", 79), new(b + 4, "Phường Tân Định", "phường", 79)]);
        Api.Divisions.Successors[(b + 2, "Phường Hiệp Thành")] = [b + 1];
        var merged = await Sync();
        Assert.Equal((1, 1, 0), (merged.Updated, merged.Retired, merged.RetiredWithoutSuccessor));

        Assert.Equal("Phường Thủ Dầu Một", await Api.ScalarAsync<string>("select name from wards where id = @id", ("id", phuCuong)));
        Assert.Equal("79", await Api.ScalarAsync<string>("select province_code from wards where id = @id", ("id", phuCuong)));
        Assert.Empty((await Json(await Client.GetAsync("/api/locations/provinces/74/wards"))).EnumerateArray());

        // Địa chỉ cũ vẫn hiển thị, kèm xã/phường hiện hành.
        var detail = await Json(await Client.GetAsync($"/api/locations/wards/{hiepThanh}"));
        Assert.NotEqual(System.Text.Json.JsonValueKind.Null, detail.GetProperty("retiredAt").ValueKind);
        Assert.Equal("Phường Thủ Dầu Một", detail.GetProperty("currentWard").GetProperty("name").GetString());
        var shown = await Json(await Send(HttpMethod.Get, $"/api/landlord/properties/{propertyId}", null, token));
        Assert.True(shown.GetProperty("wardIsRetired").GetBoolean());

        // Không chọn mới được xã đã ngừng; sửa thông tin khác thì giữ được; chuyển sang xã mới thì hết cờ.
        await AssertError(await Post("/api/landlord/properties", PropertyBody(hiepThanh), accessToken: token), HttpStatusCode.BadRequest, "VALIDATION_FAILED");
        Assert.Equal(HttpStatusCode.OK, (await Send(HttpMethod.Put, $"/api/landlord/properties/{propertyId}", PropertyBody(hiepThanh, "Nhà trọ mới"), token)).StatusCode);
        var moved = await Json(await Send(HttpMethod.Put, $"/api/landlord/properties/{propertyId}", PropertyBody(phuCuong), token));
        Assert.False(moved.GetProperty("wardIsRetired").GetBoolean());

        // Xã quay lại danh mục (nguồn sửa lỗi) thì dùng lại được.
        Api.Divisions.Snapshot = Snapshot(
            [new(79, "Thành phố Hồ Chí Minh", "thành phố trung ương")],
            [new(b + 1, "Phường Thủ Dầu Một", "phường", 79), new(b + 2, "Phường Hiệp Thành", "phường", 79), new(b + 3, "Phường Bến Thành", "phường", 79), new(b + 4, "Phường Tân Định", "phường", 79)]);
        Assert.Equal(1, (await Sync()).Reactivated);
        Assert.Null(await Api.ScalarAsync<int?>("select replaced_by_id from wards where id = @id", ("id", hiepThanh)));
    }

    [Fact]
    public async Task Bad_source_data_changes_nothing()
    {
        await RetireEverything();
        Api.Divisions.Snapshot = Snapshot(
            [new(1, "Thành phố Hà Nội", "thành phố trung ương")],
            [new(b + 1, "Phường A", "phường", 1), new(b + 2, "Phường B", "phường", 1), new(b + 3, "Phường C", "phường", 1)]);
        await Sync();

        // Loại đơn vị lạ, xã thuộc tỉnh không có, quá ít xã: bỏ cả lần đồng bộ.
        Api.Divisions.Snapshot = Snapshot(
            [new(1, "Thành phố Hà Nội", "thành phố trung ương")],
            [new(b + 1, "Phường A mới", "phường", 1), new(b + 2, "Thôn B", "thôn", 1), new(b + 3, "Phường C", "phường", 2)]);
        Assert.Equal("WARD_SYNC_REJECTED", (await Assert.ThrowsAsync<AppException>(Sync)).Code);
        Api.Divisions.Snapshot = Snapshot([new(1, "Thành phố Hà Nội", "thành phố trung ương")], [new(b + 1, "Phường A", "phường", 1)]);
        Assert.Equal("WARD_SYNC_REJECTED", (await Assert.ThrowsAsync<AppException>(Sync)).Code);

        // Dữ liệu trông hợp lệ nhưng làm mất nhiều xã mà không có bảng chuyển đổi: nhiều khả năng nguồn sai, không áp dụng.
        Api.Divisions.Snapshot = Snapshot(
            [new(1, "Thành phố Hà Nội", "thành phố trung ương")],
            [new(b + 1, "Phường A", "phường", 1), new(b + 7, "Phường X", "phường", 1), new(b + 8, "Phường Y", "phường", 1)]);
        Assert.Equal("WARD_SYNC_REJECTED", (await Assert.ThrowsAsync<AppException>(Sync)).Code);

        Assert.Equal(3, await Api.ScalarAsync<long>("select count(*) from wards where retired_at is null"));
        Assert.Equal("Phường A", await Api.ScalarAsync<string>("select name from wards where code = @c", ("c", (b + 1).ToString("D5"))));
    }

    [Fact]
    public async Task Only_admins_can_trigger_a_sync()
    {
        var tenant = AccessOf(await CreateVerifiedAccount(NewEmail()));
        await AssertError(await Post("/api/admin/locations/sync", null, accessToken: tenant), HttpStatusCode.Forbidden, "FORBIDDEN");

        var email = NewEmail();
        await CreateVerifiedAccount(email);
        await Api.ExecuteAsync("update users set role = 'Admin' where email = @e", ("e", email));
        var admin = AccessOf(await Json(await Post("/api/auth/login", new { account = email, password = GoodPassword })));

        await RetireEverything();
        Api.Divisions.Snapshot = Snapshot(
            [new(1, "Thành phố Hà Nội", "thành phố trung ương")],
            [new(b + 1, "Phường A", "phường", 1), new(b + 2, "Phường B", "phường", 1), new(b + 3, "Phường C", "phường", 1)]);
        var ok = await Json(await Post("/api/admin/locations/sync", null, accessToken: admin));
        Assert.Equal(3, ok.GetProperty("added").GetInt32());

        Api.Divisions.FailNext = true;
        await AssertError(await Post("/api/admin/locations/sync", null, accessToken: admin), HttpStatusCode.ServiceUnavailable, "WARD_SOURCE_UNAVAILABLE");
    }

    [Theory]
    [InlineData("Xã Hiệp Hoà", "Xã Hiệp Hòa")]
    [InlineData("Xã Điềm Thuỵ", "Xã Điềm Thụy")]
    [InlineData("Phường  Khoẻ", "Phường Khỏe")]
    [InlineData("Xã Quý Hòa", "Xã Quý Hòa")]
    [InlineData("Xã Quỳnh Lưu", "Xã Quỳnh Lưu")]
    [InlineData("Tỉnh Khánh Hoà", "Tỉnh Khánh Hòa")]
    [InlineData("Phường Hoàng Mai", "Phường Hoàng Mai")]
    public void Names_use_modern_tone_marks(string input, string expected) =>
        Assert.Equal(expected, RoomMate.Application.Services.VietnameseText.Normalize(input));

    // ---------- Helpers ----------

    private static DivisionSnapshot Snapshot(List<DivisionProvince> provinces, List<DivisionWard> wards) => new(provinces, wards, []);

    private async Task<WardSyncResult> Sync()
    {
        using var scope = Api.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<IWardSyncService>().SyncAsync(CancellationToken.None);
    }

    /// <summary>Wards do test khác tạo không có trong danh mục giả; đánh dấu ngừng trước để không tính vào lần đồng bộ này.</summary>
    private Task RetireEverything() => Api.ExecuteAsync("update wards set retired_at = now() where retired_at is null");

    private async Task<int> WardId(int code) =>
        (await Api.ScalarAsync<int?>("select id from wards where code = @c", ("c", code.ToString("D5")))).GetValueOrDefault();

    private static object PropertyBody(int wardId, string name = "Nhà trọ Hoa Sen") => new
    {
        name, addressLine = "12 Lý Thường Kiệt", wardId, latitude = 10.98, longitude = 106.65,
        electricityPrice = 3_500, waterPrice = 100_000, waterBillingType = "PerPerson",
        internetFee = 0, internetBillingType = "PerRoom", trashFee = 0, trashBillingType = "PerRoom",
        parkingFee = 0, parkingBillingType = "PerPerson", curfewTime = (string?)null, sharedWithLandlord = false, allowPets = false,
    };
}
