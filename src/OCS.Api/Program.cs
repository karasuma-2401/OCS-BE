using dotenv.net;
using OCS.Api.Configuration;
using OCS.Api.Context.Seeds;
using OCS.Api.Extensions;

var builder = WebApplication.CreateBuilder(args);

if (args.Contains("--seed-full", StringComparer.Ordinal))
{
    try
    {
        await FullShopSeedCommand.RunAsync(builder);
    }
    catch (Exception ex)
    {
        Console.Error.WriteLine($"Seed OCS: {ex.GetBaseException().Message}");
        Environment.ExitCode = 1;
    }
    return;
}

// Local secrets are loaded in Development; explicit environment variables take precedence.
if (builder.Environment.IsDevelopment())
{
    var envPath = Path.GetFullPath(Path.Combine(builder.Environment.ContentRootPath, "..", "..", ".env"));
    if (File.Exists(envPath))
    {
        DotEnv.Load(new DotEnvOptions(envFilePaths: [envPath], overwriteExistingVars: false));
    }
    else
    {
        DotEnv.Load(new DotEnvOptions(probeForEnv: true, probeLevelsToSearch: 6, overwriteExistingVars: false));
    }

    builder.Configuration.AddEnvironmentVariables();
}

ProductionConfiguration.Validate(builder.Configuration, builder.Environment);

builder.Services.AddOcsApi(builder.Configuration);

var app = builder.Build();

if (await CliCommandRunner.TryRunAsync(app, args))
{
    return;
}

app.UseOcsApi();

app.Run();

public partial class Program;
