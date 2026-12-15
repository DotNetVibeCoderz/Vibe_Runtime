// The descriptive attributes of System.ComponentModel: an enum's
// [Description], a property's [DisplayName].
namespace System.ComponentModel;

[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method | AttributeTargets.Property | AttributeTargets.Event)]
public class DisplayNameAttribute(string displayName) : Attribute
{
    public DisplayNameAttribute() : this(string.Empty)
    {
    }

    public virtual string DisplayName { get; } = displayName;
}

[AttributeUsage(AttributeTargets.All)]
public class DescriptionAttribute(string description) : Attribute
{
    public DescriptionAttribute() : this(string.Empty)
    {
    }

    public virtual string Description { get; } = description;
}

[AttributeUsage(AttributeTargets.All)]
public class CategoryAttribute(string category) : Attribute
{
    public CategoryAttribute() : this("Default")
    {
    }

    public string Category { get; } = category;
}

[AttributeUsage(AttributeTargets.All)]
public class DefaultValueAttribute : Attribute
{
    public DefaultValueAttribute(object? value) => Value = value;
    public DefaultValueAttribute(string? value) => Value = value;
    public DefaultValueAttribute(bool value) => Value = value;
    public DefaultValueAttribute(int value) => Value = value;
    public DefaultValueAttribute(long value) => Value = value;
    public DefaultValueAttribute(double value) => Value = value;

    public virtual object? Value { get; }
}

[AttributeUsage(AttributeTargets.All)]
public sealed class BrowsableAttribute(bool browsable) : Attribute
{
    public bool Browsable { get; } = browsable;
}

[AttributeUsage(AttributeTargets.All)]
public sealed class ReadOnlyAttribute(bool isReadOnly) : Attribute
{
    public bool IsReadOnly { get; } = isReadOnly;
}
