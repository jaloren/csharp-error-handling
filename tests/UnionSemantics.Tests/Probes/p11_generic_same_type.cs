public record X; public record Y; public record Z;
public union A(X, Y);
public union B(A, Z);
public union C(X, Y, Z);
public union R<T, E>(T, E);
public static class P { public static void Main() { R<string,string> r = "a"; Console.WriteLine(r.Value); }}
