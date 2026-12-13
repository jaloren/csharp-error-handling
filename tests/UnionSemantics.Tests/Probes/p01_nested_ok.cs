public record X; public record Y; public record Z;
public union A(X, Y);
public union B(A, Z);
public union C(X, Y, Z);
public static class P { public static void Main() {
  B b1 = new Z(); B b2 = (A)new X(); A a = new Y(); B b3 = a;
  foreach (var b in new[]{b1,b2,b3}) Console.WriteLine(b switch { A inner => inner switch { X => "A.X", Y => "A.Y" }, Z => "Z" });
}}
