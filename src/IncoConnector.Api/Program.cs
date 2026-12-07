using IncoConnector.Api;

var host = await LocalApi.StartAsync();
Console.WriteLine("Open the new UI: " + host.LaunchUrl);
try { await host.App.WaitForShutdownAsync(); }
finally { await host.App.DisposeAsync(); }
