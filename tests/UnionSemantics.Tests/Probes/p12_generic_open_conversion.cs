public record X; public record Y; public record Z;
public union A(X, Y);
public union B(A, Z);
public union C(X, Y, Z);
public union R<T, E>(T, E);
public static class P {
  static R<T,E> Lift<T,E>(T v) => v;
  public static void Main() { Console.WriteLine(Lift<int,string>(5).Value); }}
