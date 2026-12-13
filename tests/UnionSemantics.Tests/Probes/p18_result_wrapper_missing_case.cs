public record Order(int Id);
public record OutOfStock(string Sku); public record CustomerNotFound(int Id);
public union PlaceOrderError(OutOfStock, CustomerNotFound);
public record Ok<T>(T Value); public record Err<E>(E Error);
public union Result<T, E>(Ok<T>, Err<E>);
public static class P {
  public static void Main() {
    Result<Order, PlaceOrderError> r = new Ok<Order>(new Order(1));
    Console.WriteLine(r switch { Ok<Order>(var o) => "ok", Err<PlaceOrderError>(OutOfStock s) => "oos" });
  }}
