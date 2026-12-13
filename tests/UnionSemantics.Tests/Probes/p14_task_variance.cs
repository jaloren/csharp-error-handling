public record X; public record Y; public record Z;
public union A(X, Y);
public union B(A, Z);
public union C(X, Y, Z);
public static class P {
  static Task<A> G() => Task.FromResult<A>(new X());
  static Task<B> H() => G();
  public static void Main() {}}
