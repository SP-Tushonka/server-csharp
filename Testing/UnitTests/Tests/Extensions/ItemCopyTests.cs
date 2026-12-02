using System.Collections;
using System.Reflection;
using System.Text.Json;
using NUnit.Framework;
using SPTarkov.Server.Core.Extensions;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Enums;
using SPTarkov.Server.Core.Utils;

namespace UnitTests.Tests.Extensions;

[TestFixture]
public class ItemCopyTests
{
    [SetUp]
    public void Setup()
    {
        DI.GetInstance().GetService<JsonUtil>();
    }

    [Test]
    public void DeepCopy_FullyPopulatedItem_SharesNoMutableObject()
    {
        var item = (Item)Populate(typeof(Item), 0)!;
        item.Location = (ItemLocation)Populate(typeof(ItemLocation), 0)!;

        var copy = item.DeepCopy();

        AssertNothingShared(item, copy, "Item");
    }

    [Test]
    public void DeepCopy_FullyPopulatedItem_KeepsEveryValue()
    {
        var item = (Item)Populate(typeof(Item), 0)!;
        item.Location = (ItemLocation)Populate(typeof(ItemLocation), 0)!;

        var copy = item.DeepCopy();

        Assert.That(
            JsonSerializer.Serialize(copy, JsonUtil.JsonSerializerOptionsNoIndent),
            Is.EqualTo(JsonSerializer.Serialize(item, JsonUtil.JsonSerializerOptionsNoIndent))
        );
    }

    [Test]
    public void DeepCopy_List_CopiesEveryItem()
    {
        var root = new Item { Id = new MongoId(), Template = ItemTpl.AMMOBOX_127X33_COPPER_20RND };
        var child = new Item
        {
            Id = new MongoId(),
            Template = ItemTpl.AMMO_127X33_COPPER,
            ParentId = root.Id,
            Upd = new Upd { StackObjectsCount = 20 },
        };
        List<Item> items = [root, child];

        var copies = items.DeepCopy();
        copies[1].Upd!.StackObjectsCount = 1;

        Assert.That(copies, Has.Count.EqualTo(2));
        Assert.That(copies[0], Is.Not.SameAs(root));
        Assert.That(child.Upd.StackObjectsCount, Is.EqualTo(20));
    }

    private static object? Populate(Type type, int depth)
    {
        var underlying = Nullable.GetUnderlyingType(type) ?? type;
        if (underlying == typeof(string))
        {
            return "text";
        }

        if (underlying == typeof(MongoId))
        {
            return new MongoId();
        }

        if (underlying.IsEnum)
        {
            return Enum.GetValues(underlying).GetValue(0);
        }

        if (underlying.IsPrimitive || underlying == typeof(decimal))
        {
            return Convert.ChangeType(1, underlying);
        }

        if (underlying.IsValueType)
        {
            return Activator.CreateInstance(underlying);
        }

        if (underlying == typeof(object) || depth > 4)
        {
            return null;
        }

        if (underlying.IsGenericType && underlying.GetGenericTypeDefinition() == typeof(Dictionary<,>))
        {
            var arguments = underlying.GetGenericArguments();
            var dictionary = (IDictionary)Activator.CreateInstance(underlying)!;
            dictionary.Add(Populate(arguments[0], depth + 1)!, Populate(arguments[1], depth + 1));
            return dictionary;
        }

        var elementType = GetElementType(underlying);
        if (elementType is not null)
        {
            var list = (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(elementType))!;
            list.Add(Populate(elementType, depth + 1));
            return list;
        }

        var instance = Activator.CreateInstance(underlying)!;
        foreach (var property in underlying.GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            if (property.CanWrite && property.GetIndexParameters().Length == 0)
            {
                property.SetValue(instance, Populate(property.PropertyType, depth + 1));
            }
        }

        return instance;
    }

    private static Type? GetElementType(Type type)
    {
        if (
            type == typeof(string)
            || !typeof(IEnumerable).IsAssignableFrom(type)
                && !(type.IsGenericType && type.GetGenericTypeDefinition() == typeof(IEnumerable<>))
        )
        {
            return null;
        }

        return type.IsGenericType ? type.GetGenericArguments()[0] : null;
    }

    private static void AssertNothingShared(object original, object copy, string path)
    {
        if (original is ItemLocationOrIndex location && location.Value is not null)
        {
            AssertNothingShared(location.Value, ((ItemLocationOrIndex)copy).Value!, path);
            return;
        }

        if (original.GetType().IsValueType || original is string)
        {
            return;
        }

        Assert.That(copy, Is.Not.SameAs(original), $"{path} is shared between the original and the copy");

        if (original is IDictionary originalDictionary && copy is IDictionary copyDictionary)
        {
            foreach (DictionaryEntry entry in originalDictionary)
            {
                if (entry.Value is not null)
                {
                    AssertNothingShared(entry.Value, copyDictionary[entry.Key]!, $"{path}[{entry.Key}]");
                }
            }

            return;
        }

        if (original is IEnumerable originalItems && copy is IEnumerable copyItems)
        {
            var copies = copyItems.Cast<object?>().ToList();
            var index = 0;
            foreach (var element in originalItems)
            {
                if (element is not null)
                {
                    AssertNothingShared(element, copies[index]!, $"{path}[{index}]");
                }

                index++;
            }

            return;
        }

        foreach (var property in original.GetType().GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            if (property.GetIndexParameters().Length > 0 || property.Name == "EqualityContract")
            {
                continue;
            }

            var value = property.GetValue(original);
            if (value is not null)
            {
                AssertNothingShared(value, property.GetValue(copy)!, $"{path}.{property.Name}");
            }
        }
    }
}
