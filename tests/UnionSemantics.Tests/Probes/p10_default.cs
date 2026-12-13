public record X; public record Y; public record Z;
public union A(X, Y);
public union B(A, Z);
public union C(X, Y, Z);
public static class P { public static void Main() {
  C c = default;
  Console.WriteLine(c.Value is null);
  try { Console.WriteLine(c switch { X => 1, Y => 2, Z => 3 }); } catch (Exception e) { Console.WriteLine(e.GetType().Name); }
  C[] arr = new C[1]; Console.WriteLine(arr[0].Value is null);
}}
