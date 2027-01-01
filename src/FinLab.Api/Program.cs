using FinLab.Api;
using FinLab.Core;

if (args.Length > 0 && args[0] == "--snapshot")
{
    if (args.Length != 3) { Console.Error.WriteLine("Usage: --snapshot SOURCE_DIRECTORY NEW_DESTINATION_DIRECTORY (stop FinLab first)."); Environment.ExitCode = 2; return; }
    try { DatabaseSnapshot.Copy(args[1], args[2]); Console.WriteLine("Local SQLite snapshot created and verified. Keep it private."); }
    catch (Exception) { Console.Error.WriteLine("Snapshot failed. Check that the source contains both databases, FinLab is stopped, and the destination is new and writable. No existing directory was replaced."); Environment.ExitCode = 1; }
    return;
}
var app = FinLabHost.Build(args);
app.Lifetime.ApplicationStarted.Register(() =>
    Console.WriteLine($"FinLab v{PdfInspector.Version} is ready at http://localhost:5074 (Ctrl+C to stop)."));
app.Run();
