using FinLab.Api;
using FinLab.Core;

var app = FinLabHost.Build(args);
app.Lifetime.ApplicationStarted.Register(() =>
    Console.WriteLine($"FinLab v{PdfInspector.Version} is ready at http://localhost:5074 (Ctrl+C to stop)."));
app.Run();
