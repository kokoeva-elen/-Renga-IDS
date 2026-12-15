using RengaIdsChecker.Core.Tests;

// Использование:
//   dotnet run                         — модульные тесты
//   dotnet run -- --filter Pattern     — выбранные тесты
//   dotnet run -- --conformance <TestCases> <fixtures> [--verbose]  — набор buildingSMART
var argv = args.ToList();
if (argv.Count >= 3 && argv[0] == "--conformance")
{
    var results = Conformance.Run(argv[1], argv[2]);
    var mismatches = Conformance.Report(results, Path.GetFileName(Path.GetFullPath(argv[1])), argv.Contains("--verbose"));
    return mismatches == 0 ? 0 : 2;
}

string? filter = null;
var fi = argv.IndexOf("--filter");
if (fi >= 0 && fi + 1 < argv.Count)
{
    filter = argv[fi + 1];
}

return TestRunner.RunAll(filter) == 0 ? 0 : 1;
