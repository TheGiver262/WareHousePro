using System;
using System.Threading.Tasks;
using QuanLyHangHoa.Models;
using QuanLyHangHoa.Services;
using QuanLyHangHoa.Inventory;
using QuanLyHangHoa.ViewModels;
using Xunit;
namespace QuanLyHangHoa.Tests.Services;
public class CategoryUnitFormValidationQaTests
{
    [Theory]
    [InlineData(" ", "valid")]
    [InlineData("valid", "  ")]
    [InlineData("", "")]
    [InlineData(null, "valid")]
    public async Task Invalid_category_unit_fields_never_start_a_database_write(string? code, string? name)
    {
        var c = new Category { CategoryCode = code!, DisplayName = name! };
        var u = new Unit { UnitCode = code!, DisplayName = name! };
        Assert.False(new CategoryEditViewModel(c).CanConfirm);
        Assert.False(new UnitEditViewModel(u).CanConfirm);
        var cs = new CategoryService(() => throw new Exception("Unexpected database access"));
        var us = new UnitService(() => throw new Exception("Unexpected database access"));
        await Assert.ThrowsAsync<InventoryDomainException>(() => cs.AddAsync(c, 1, Guid.NewGuid()));
        await Assert.ThrowsAsync<InventoryDomainException>(() => us.AddAsync(u, 1, Guid.NewGuid()));
        await Assert.ThrowsAsync<InventoryDomainException>(() => cs.UpdateAsync(1, c, new byte[8], 1, Guid.NewGuid()));
        await Assert.ThrowsAsync<InventoryDomainException>(() => us.UpdateAsync(1, u, new byte[8], 1, Guid.NewGuid()));
    }
    [Fact]
    public void Valid_length_boundaries_match_database_contract()
    {
        var c = new CategoryEditViewModel { CategoryCode = new string('A', 50), DisplayName = new string('B', 200) };
        var u = new UnitEditViewModel { UnitCode = new string('A', 50), DisplayName = new string('B', 100) };
        Assert.True(c.CanConfirm); Assert.True(u.CanConfirm);
        c.DisplayName += "X"; u.UnitCode += "X";
        Assert.False(c.CanConfirm); Assert.False(u.CanConfirm);
    }
}
