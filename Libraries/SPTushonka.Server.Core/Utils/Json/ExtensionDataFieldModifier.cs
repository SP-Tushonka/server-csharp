using System.Linq.Expressions;
using System.Reflection;
using System.Text.Json.Serialization.Metadata;

namespace SPTarkov.Server.Core.Utils.Json;

/// <summary>
///     Serializer modifier that reads the ExtensionData backing field the build adds to every model.
///     Reading the property instead creates and keeps an empty dictionary on every object written
/// </summary>
public static class ExtensionDataFieldModifier
{
    public static void Apply(JsonTypeInfo typeInfo)
    {
        if (typeInfo.Kind != JsonTypeInfoKind.Object)
        {
            return;
        }

        foreach (var property in typeInfo.Properties)
        {
            if (!property.IsExtensionData || property.AttributeProvider is not PropertyInfo propertyInfo)
            {
                continue;
            }

            var field = propertyInfo.DeclaringType?.GetField("_extensionData", BindingFlags.Instance | BindingFlags.NonPublic);
            if (field is not null)
            {
                property.Get = CompileFieldReader(field);
            }
        }
    }

    private static Func<object, object?> CompileFieldReader(FieldInfo field)
    {
        var instance = Expression.Parameter(typeof(object), "instance");
        var read = Expression.Field(Expression.Convert(instance, field.DeclaringType!), field);

        return Expression.Lambda<Func<object, object?>>(Expression.Convert(read, typeof(object)), instance).Compile();
    }
}
