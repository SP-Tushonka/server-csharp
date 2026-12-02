// C# 15 unions need these types, which only ship with .NET 11. Delete this file when moving to it
namespace System.Runtime.CompilerServices;

internal interface IUnion
{
    object? Value { get; }
}

[AttributeUsage(AttributeTargets.Class | AttributeTargets.Struct, AllowMultiple = false, Inherited = false)]
internal sealed class UnionAttribute : Attribute;
