public record Order(int Id);
public record OutOfStock(string Sku); public record CustomerNotFound(int Id);
public union PlaceOrderResult(Order, OutOfStock, CustomerNotFound);
public union ShipResult(Order, OutOfStock);
public static class P {
  static PlaceOrderResult Place() => new Order(1);
  // compose: Place then Ship; propagate errors — early-return style
  static ShipResult Ship(Order o) => o;
  static PlaceOrderResult PlaceAndShip() {
    var r = Place();
    if (r is not Order o) return r;
    return Ship(o) switch { Order shipped => shipped, OutOfStock e => e };
  }
  public static void Main() { Console.WriteLine(PlaceAndShip().Value); }}
