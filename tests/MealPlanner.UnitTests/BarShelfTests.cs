using MealPlanner.Domain.Entities;

namespace MealPlanner.UnitTests;

/// <summary>A pasted list sorts itself onto the shelves of the home bar.</summary>
public sealed class BarShelfTests
{
    [Theory]
    [InlineData("Gin", BarShelf.Spirits)]
    [InlineData("London Dry Gin", BarShelf.Spirits)]
    [InlineData("Rye whiskey", BarShelf.Spirits)]
    [InlineData("Cherry brandy", BarShelf.Spirits)]
    [InlineData("Sweet vermouth", BarShelf.Liqueurs)]
    [InlineData("Orange liqueur", BarShelf.Liqueurs)]       // no fruit
    [InlineData("Coffee liqueur", BarShelf.Liqueurs)]       // no mixer
    [InlineData("Irish cream", BarShelf.Liqueurs)]
    [InlineData("Kahlúa", BarShelf.Liqueurs)]
    [InlineData("Crème de cassis", BarShelf.Liqueurs)]
    [InlineData("Pimm’s", BarShelf.Liqueurs)]
    [InlineData("St-Germain", BarShelf.Liqueurs)]
    [InlineData("Rosé", BarShelf.Wine)]
    [InlineData("Sparkling wine", BarShelf.Wine)]
    [InlineData("Port", BarShelf.Wine)]
    [InlineData("Porter", BarShelf.Beer)]                   // no port
    [InlineData("Pale ale", BarShelf.Beer)]
    [InlineData("IPAs", BarShelf.Beer)]
    [InlineData("Ginger beer", BarShelf.Mixers)]            // no beer
    [InlineData("Ginger ale", BarShelf.Mixers)]             // no ale
    [InlineData("Ginger", BarShelf.Garnishes)]              // no gin
    [InlineData("Lime juice", BarShelf.Mixers)]             // no fruit
    [InlineData("Limes", BarShelf.Garnishes)]
    [InlineData("Sparkling water", BarShelf.Mixers)]
    [InlineData("Angostura bitters", BarShelf.Mixers)]
    [InlineData("Maraschino cherries", BarShelf.Garnishes)]
    [InlineData("Paper umbrellas", BarShelf.Other)]
    public void A_name_says_which_shelf(string name, BarShelf shelf) => Assert.Equal(shelf, BarShelves.Guess(name));
}
