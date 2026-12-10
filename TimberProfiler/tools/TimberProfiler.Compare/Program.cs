using TimberProfiler.Core;

if (args.Length != 3) {
  Console.Error.WriteLine("Usage: TimberProfiler.Compare <with-mod.txt> <without-mod.txt> <mod display name>");
  return 2;
}
try {
  var withMod = ReportComparison.Parse(File.ReadAllText(args[0]));
  var withoutMod = ReportComparison.Parse(File.ReadAllText(args[1]));
  Console.Write(ReportComparison.Compare(withMod, withoutMod, args[2]));
  return 0;
} catch (Exception e) {
  Console.Error.WriteLine(e.Message);
  return 1;
}
