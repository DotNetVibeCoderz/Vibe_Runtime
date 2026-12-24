// System.ComponentModel.DataAnnotations.Schema: how a class maps to a table,
// for an object-relational mapper to read. EF Core has a convention for each,
// `PropertyAttributeConventionBase<ColumnAttribute>`.
#nullable enable
using System;

namespace System.ComponentModel.DataAnnotations.Schema;

[AttributeUsage(AttributeTargets.Property | AttributeTargets.Field, AllowMultiple = false)]
public class ColumnAttribute : Attribute
{
    int _order = -1;
    string? _typeName;

    public ColumnAttribute() { }
    public ColumnAttribute(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        Name = name;
    }

    public string? Name { get; }
    public int Order
    {
        get => _order;
        set
        {
            ArgumentOutOfRangeException.ThrowIfNegative(value);
            _order = value;
        }
    }
    public string? TypeName
    {
        get => _typeName;
        set
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(value);
            _typeName = value;
        }
    }
}

[AttributeUsage(AttributeTargets.Class, AllowMultiple = false)]
public class ComplexTypeAttribute : Attribute
{
}

public enum DatabaseGeneratedOption
{
    None,
    Identity,
    Computed,
}

[AttributeUsage(AttributeTargets.Property | AttributeTargets.Field, AllowMultiple = false)]
public class DatabaseGeneratedAttribute : Attribute
{
    public DatabaseGeneratedAttribute(DatabaseGeneratedOption databaseGeneratedOption)
    {
        if (databaseGeneratedOption is < DatabaseGeneratedOption.None or > DatabaseGeneratedOption.Computed)
            throw new ArgumentOutOfRangeException(nameof(databaseGeneratedOption));
        DatabaseGeneratedOption = databaseGeneratedOption;
    }

    public DatabaseGeneratedOption DatabaseGeneratedOption { get; }
}

[AttributeUsage(AttributeTargets.Property | AttributeTargets.Field, AllowMultiple = false)]
public class ForeignKeyAttribute : Attribute
{
    public ForeignKeyAttribute(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        Name = name;
    }

    public string Name { get; }
}

[AttributeUsage(AttributeTargets.Property | AttributeTargets.Field, AllowMultiple = false)]
public class InversePropertyAttribute : Attribute
{
    public InversePropertyAttribute(string property)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(property);
        Property = property;
    }

    public string Property { get; }
}

[AttributeUsage(AttributeTargets.Class | AttributeTargets.Property | AttributeTargets.Field, AllowMultiple = false)]
public class NotMappedAttribute : Attribute
{
}

[AttributeUsage(AttributeTargets.Class, AllowMultiple = false)]
public class TableAttribute : Attribute
{
    string? _schema;

    public TableAttribute(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        Name = name;
    }

    public string Name { get; }
    public string? Schema
    {
        get => _schema;
        set
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(value);
            _schema = value;
        }
    }
}
