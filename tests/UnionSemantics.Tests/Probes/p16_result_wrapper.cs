public record Order(int Id);
public record OutOfStock(string Sku); public record CustomerNotFound(int Id);
public union PlaceOrderError(OutOfStock, CustomerNotFound);
public record Ok<T>(T Value); public record Err<E>(E Error);
public union Result<T, E>(Ok<T>, Err<E>) {
  public static implicit operator Result<T, E>(T v) => new Ok<T>(v);
  public static implicit operator Result<T, E>(E e) => new Err<E>(e);
}
public static class P {
  static Result<Order, PlaceOrderError> Place(int i) => i switch {
    0 => new Order(1),
    1 => (PlaceOrderError)new OutOfStock("sku"),
    _ => new Err<PlaceOrderError>(new CustomerNotFound(7)) };
  public static void Main() {
    for (int i = 0; i < 3; i++)
      Console.WriteLine(Place(i) switch {
        Ok<Order>(var o) => $"ok {o}",
        Err<PlaceOrderError>(OutOfStock s) => $"oos {s.Sku}",
        Err<PlaceOrderError>(CustomerNotFound c) => $"cnf {c.Id}" });
  }}
