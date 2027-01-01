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
            throw new InvalidException("Name is required");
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

    public void Consume(uint amount)
    {
        if(amount == 0)
        {
            throw new InvalidException("Amount must be greater than zero");
        }

        if(amount > Quantity)
        {
            throw new InvalidException("Amount exceeds the available quantity");
        }

        Quantity -= amount;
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
}
