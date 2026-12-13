public record X; public record Y; public record Z;
public union A(X, Y);
public union B(A, Z);
public union C(X, Y, Z);
public static class P { public static void Main() {
  C c = new Z();
  switch (c) { case X: Console.WriteLine("x"); break; case Y: Console.WriteLine("y"); break; }
  Console.WriteLine("statement fell through silently");
  Console.WriteLine(c switch { X => 1, Y => 2 });
}}
