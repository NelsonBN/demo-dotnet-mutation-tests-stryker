namespace Demo.Domain.Tests;

public sealed class ProductTest
{
    [Fact]
    public void When_Product_Is_Created_Then_It_Should_Have_A_Valid_Id_And_Fields_Filled()
    {
        // Arrange
        var name = "Product Name";
        var quantity = 10u;


        // Act
        var product = Product.Create(name, quantity);


        // Assert
        product.Id.Should().NotBeEmpty();
        product.Name.Should().Be(name);
        product.Quantity.Should().Be(quantity);
    }

    [Fact]
    public void When_Product_Is_Created_With_Empty_Name_Then_It_Should_Throw_InvalidException()
    {
        // Arrange
        var name = "";
        var quantity = 10u;


        // Act
        var act = () => Product.Create(name, quantity);


        // Assert
        act.Should().Throw<InvalidException>();
    }

    [Fact]
    public void When_Update_Is_Called_With_Empty_Name_Then_It_Should_Throw_InvalidException()
    {
        // Arrange
        var product = Product.Create("Product Name", 10);
        var name = "";
        var quantity = 10u;


        // Act
        var act = () => product.Update(name, quantity);


        // Assert
        act.Should().Throw<InvalidException>();
    }

    [Fact]
    public void When_Update_Is_Called_Then_It_Should_Update_The_Fields()
    {
        // Arrange
        var product = Product.Create("Product Name", 10);
        var name = "New Product Name";
        var quantity = 20u;


        // Act
        product.Update(name, quantity);


        // Assert
        product.Name.Should().Be(name);
        product.Quantity.Should().Be(quantity);
    }

    [Fact]
    public void When_Quantity_Is_Below_Threshold_Then_IsLowStock_Should_Return_True()
    {
        // Arrange
        var product = Product.Create("Product Name", 5);

        // Act
        var act = product.IsLowStock(10);

        // Assert
        act.Should().BeTrue();
    }

    [Fact]
    public void When_Quantity_Is_Equal_To_Threshold_Then_IsLowStock_Should_Return_False()
    {
        // Arrange
        var product = Product.Create("Product Name", 10);

        // Act
        var act = product.IsLowStock(10);

        // Assert
        act.Should().BeFalse();
    }

    [Fact]
    public void When_Quantity_Is_Above_Threshold_Then_IsLowStock_Should_Return_False()
    {
        // Arrange
        var product = Product.Create("Product Name", 15);

        // Act
        var act = product.IsLowStock(10);

        // Assert
        act.Should().BeFalse();
    }

    [Fact]
    public void When_Restock_Is_Called_Then_It_Should_Increase_The_Quantity()
    {
        // Arrange
        var product = Product.Create("Product Name", 10);

        // Act
        product.Restock(5);

        // Assert
        product.Quantity.Should().Be(15u);
    }

    [Fact]
    public void When_Restock_Is_Called_With_Zero_Amount_Then_It_Should_Throw_InvalidException()
    {
        // Arrange
        var product = Product.Create("Product Name", 10);

        // Act
        var act = () => product.Restock(0);

        // Assert
        act.Should().Throw<InvalidException>();
    }

    [Fact]
    public void When_Consume_Is_Called_Then_It_Should_Decrease_The_Quantity()
    {
        // Arrange
        var product = Product.Create("Product Name", 10);

        // Act
        product.Consume(4);

        // Assert
        product.Quantity.Should().Be(6u);
    }

    [Fact]
    public void When_Consume_Is_Called_With_The_Whole_Quantity_Then_Quantity_Should_Be_Zero()
    {
        // Arrange
        var product = Product.Create("Product Name", 10);

        // Act
        product.Consume(10);

        // Assert
        product.Quantity.Should().Be(0u);
    }

    [Fact]
    public void When_Consume_Is_Called_With_Zero_Amount_Then_It_Should_Throw_InvalidException()
    {
        // Arrange
        var product = Product.Create("Product Name", 10);

        // Act
        var act = () => product.Consume(0);

        // Assert
        act.Should().Throw<InvalidException>().WithMessage("Amount must be greater than zero");
        product.Quantity.Should().Be(10u);
    }

    [Fact]
    public void When_Consume_Is_Called_With_More_Than_Available_Then_It_Should_Throw_InvalidException()
    {
        // Arrange
        var product = Product.Create("Product Name", 10);

        // Act
        var act = () => product.Consume(11);

        // Assert
        act.Should().Throw<InvalidException>().WithMessage("Amount exceeds the available quantity");
        product.Quantity.Should().Be(10u);
    }
}
