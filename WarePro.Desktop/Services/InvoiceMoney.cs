using System;

namespace QuanLyHangHoa.Services;

// The SQL schema stores currency to two decimals. Sum already-rounded line values
// so the invoice header, tax, amount due and printed/exported lines always agree.
internal static class InvoiceMoney
{
    internal static decimal SubTotal(decimal quantity, decimal price) =>
        Math.Round(quantity * price, 2, MidpointRounding.AwayFromZero);

    internal static decimal Tax(decimal subTotal, decimal rate) =>
        Math.Round(subTotal * rate, 2, MidpointRounding.AwayFromZero);

    internal static decimal LineTotal(decimal quantity, decimal price, decimal rate)
    {
        var subTotal = SubTotal(quantity, price);
        return subTotal + Tax(subTotal, rate);
    }
}
