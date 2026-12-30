using GuguPet;

string? qaPath = null;
foreach (var arg in args)
{
    if (arg.StartsWith("--render-qa=", StringComparison.OrdinalIgnoreCase))
        qaPath = arg["--render-qa=".Length..].Trim('"');
}

var result = SelfTestRunner.Run(host: null, renderQaPath: qaPath);
foreach (var line in result.Checks)
    Console.WriteLine(line);

if (result.QaImagePath is not null && qaPath is not null)
    Console.WriteLine($"QA_IMAGE={result.QaImagePath}");

return result.Passed ? 0 : 1;
