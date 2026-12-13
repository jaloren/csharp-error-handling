public union IntOrErr(int, string);
public static class P { public static void Main() {
  long before = GC.GetAllocatedBytesForCurrentThread();
  int sum = 0; for (int i = 0; i < 1000; i++) { IntOrErr u = i; if (u is int v) sum += v; }
  Console.WriteLine($"bytes/iter ~{(GC.GetAllocatedBytesForCurrentThread()-before)/1000}");
}}
