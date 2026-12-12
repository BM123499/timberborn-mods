namespace TimberProfiler.Core {
  internal sealed class ReportPhase {
    public string Name;
    public double MainMs, WorkerMs;
    public long Calls;
  }
}
