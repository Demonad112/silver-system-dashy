using Board.Audit;
using Board.Collectors.Mail;
using Board.Platform.Hosting;

namespace Board.Cli;

public static class Program
{
    public static async Task<int> Main(string[] args)
    {
        using var cts = new CancellationTokenSource();
        Console.CancelKeyPress += (_, e) =>
        {
            e.Cancel = true;
            cts.Cancel();
        };

        if (args.Length > 0 && args[0] == "audit")
        {
            return await AuditCommands.RunAsync(args[1..], RuntimeAuditCli.Default(), Console.Out, Console.Error, cts.Token).ConfigureAwait(false);
        }

        if (args.Length > 0 && args[0] == "rules")
        {
            return CliRunner.Run(args, Console.Out, Console.Error, Directory.GetCurrentDirectory());
        }

        if (args.Length > 0 && args[0] == "collect")
        {
            return await MailCommands.CollectAsync(args[1..], MailCliEnvironment.Default(), Console.Out, Console.Error, cts.Token).ConfigureAwait(false);
        }

        if (args.Length > 0 && args[0] == "doctor")
        {
            return await MailCommands.DoctorAsync(args[1..], MailCliEnvironment.Default(), Console.Out, Console.Error, cts.Token).ConfigureAwait(false);
        }

        await Console.Error.WriteLineAsync("usage: board-cli audit verify|anchor ... | rules replay --corpus <dir> [--rules <dir>] | collect --source mail --dry-run | doctor mail [--online]").ConfigureAwait(false);
        return 2;
    }
}
