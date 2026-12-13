public record X; public record Y; public record Z;
public union A(X, Y);
public union B(A, Z);
public union C(X, Y, Z);
public static class P {
  static async Task<B> F(int i) { await Task.Yield(); if (i == 0) return new Z(); return (A)new X(); }
  static async Task<A> G() { await Task.Yield(); return new X(); }
  static async Task<B> H() { A a = await G(); return a; }
  public static async Task Main() { Console.WriteLine((await F(0)).Value); Console.WriteLine((await F(1)).Value); Console.WriteLine((await H()).Value); }}
