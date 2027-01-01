using System;

namespace Demo.Domain;

public sealed class Product
{
    public Guid Id { get; private set; }
    public string Name { get; private set; } = default!;
    public uint Quantity { get; private set; }

    private Product() { }


    public void Update(string? name, uint quantity)
    {
        if(string.IsNullOrWhiteSpace(name))
        {
            throw new InvalidException("Name is required"); // temporary: verifies the SonarCloud import
        }

        Name = name;
        Quantity = quantity;
    }

    public bool IsLowStock(uint threshold)
        => Quantity < threshold;

    public void Restock(uint amount)
    {
        if(amount == 0)
        {
            throw new InvalidException("Amount must be greater than zero");
        }

        Quantity += amount;
    }

    public static Product Create(string? name, uint quantity)
    {
        if(string.IsNullOrWhiteSpace(name))
        {
            throw new InvalidException("Name is required");
        }

        return new()
        {
            Id = Guid.NewGuid(),
            Name = name,
            Quantity = quantity
        };
    }

    public string TemporaryLabel() => "temporary";
}
