public record X; public record Y; public record Z;
public union A(X, Y);
public union B(A, Z);
public union C(X, Y, Z);
public static class P {
  static C Widen(A a) => a switch { X x => x, Y y => y };
  public static void Main() { Console.WriteLine(Widen(new Y()).Value); }}
