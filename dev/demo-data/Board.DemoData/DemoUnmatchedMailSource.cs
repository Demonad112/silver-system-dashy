using Board.Web.Model;

namespace Board.DemoData;

/// <summary>Synthetic unmatched mail for demo mode (B06d), so the count, list and subject view have something to show.</summary>
public sealed class DemoUnmatchedMailSource : IUnmatchedMailSource
{
    private readonly IReadOnlyList<(UnmatchedMail Mail, string Subject)> items;

    public DemoUnmatchedMailSource(TimeProvider clock)
    {
        ArgumentNullException.ThrowIfNull(clock);
        var now = clock.GetUtcNow();
        items =
        [
            (new UnmatchedMail("demo-unmatched-1", now.AddHours(-3), "mail-msgid", "<u1.synthetic@new-prospect.example>"), "Quote request for 12 laptops"),
            (new UnmatchedMail("demo-unmatched-2", now.AddDays(-2), "mail-msgid", "<u2.synthetic@vendor.example>"), "Renewal notice: firewall subscription"),
            (new UnmatchedMail("demo-unmatched-3", now.AddDays(-9), "mail-msgid", "<u3.synthetic@shared-domain.example>"), "Printer jammed again"),
        ];
    }

    public Task<int> CountAsync(DateTimeOffset since, CancellationToken ct) => Task.FromResult(items.Count(i => i.Mail.At >= since));

    public Task<IReadOnlyList<UnmatchedMail>> ListAsync(DateTimeOffset since, int limit, CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<UnmatchedMail>>(items.Where(i => i.Mail.At >= since).Take(limit).Select(i => i.Mail).ToList());

    public Task<UnmatchedMail?> FindAsync(string eventId, CancellationToken ct) =>
        Task.FromResult(items.Where(i => i.Mail.EventId == eventId).Select(i => i.Mail).FirstOrDefault());

    public Task<string?> SubjectAsync(string eventId, CancellationToken ct) =>
        Task.FromResult(items.Where(i => i.Mail.EventId == eventId).Select(i => (string?)i.Subject).FirstOrDefault());
}
