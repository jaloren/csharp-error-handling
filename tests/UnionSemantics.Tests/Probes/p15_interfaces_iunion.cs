using System.Runtime.CompilerServices;
public interface IError { string Code { get; } }
public interface ITransient : IError { TimeSpan? RetryAfter { get; } }
public record NotFound(string What) : IError { public string Code => "not_found"; }
public record Timeout(TimeSpan? RetryAfter) : ITransient { public string Code => "timeout"; }
public record Order(int Id);
public union GetOrderError(NotFound, Timeout) : IError { public string Code => ((IError)Value!).Code; }
public union GetOrderResult(Order, NotFound, Timeout);
public static class Errors {
  public static bool IsTransient<U>(U u) where U : IUnion => u.Value is ITransient;
  public static bool IsError<U>(U u) where U : IUnion => u.Value is IError;
}
public static class P { public static void Main() {
  GetOrderResult r = new Timeout(TimeSpan.FromSeconds(1));
  Console.WriteLine($"{Errors.IsTransient(r)} {Errors.IsError(r)}");
  GetOrderResult ok = new Order(1); Console.WriteLine($"{Errors.IsTransient(ok)} {Errors.IsError(ok)}");
  GetOrderError e = new NotFound("o"); Console.WriteLine(e.Code);
  Console.WriteLine(r is ITransient t ? $"retry {t.RetryAfter}" : "no");
  IUnion boxed = r; Console.WriteLine(boxed.Value);
}}
