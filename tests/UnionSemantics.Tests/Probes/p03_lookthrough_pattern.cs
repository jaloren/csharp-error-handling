public record X; public record Y; public record Z;
public union A(X, Y);
public union B(A, Z);
public union C(X, Y, Z);
public static class P { public static void Main() {
  B b = (A)new X();
  Console.WriteLine(b switch { X => "x", Y => "y", Z => "z" });
}}
