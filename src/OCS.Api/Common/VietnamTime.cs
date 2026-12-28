namespace OCS.Api.Common;

public static class VietnamTime
{
    public static readonly TimeSpan Offset = TimeSpan.FromHours(7);

    public static DateTimeOffset Now(TimeProvider? clock = null) =>
        (clock ?? TimeProvider.System).GetUtcNow().ToOffset(Offset);

    public static DateTimeOffset ToVietnamTime(DateTimeOffset value) =>
        value.ToOffset(Offset);
}
