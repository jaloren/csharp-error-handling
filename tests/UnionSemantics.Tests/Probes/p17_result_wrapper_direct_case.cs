public record Order(int Id);
public record OutOfStock(string Sku); public record CustomerNotFound(int Id);
public union PlaceOrderError(OutOfStock, CustomerNotFound);
public record Ok<T>(T Value); public record Err<E>(E Error);
public union Result<T, E>(Ok<T>, Err<E>) {
  public static implicit operator Result<T, E>(T v) => new Ok<T>(v);
  public static implicit operator Result<T, E>(E e) => new Err<E>(e);
}
public static class P {
  static Result<Order, PlaceOrderError> Place() => new OutOfStock("sku");
  public static void Main() { Console.WriteLine(Place().Value); }}
