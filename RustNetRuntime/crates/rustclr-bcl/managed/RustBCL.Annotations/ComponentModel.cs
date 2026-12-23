// The descriptive attributes of System.ComponentModel: an enum's
// [Description], a property's [DisplayName].
namespace System.ComponentModel;

[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method | AttributeTargets.Property | AttributeTargets.Event)]
public class DisplayNameAttribute(string displayName) : Attribute
{
    public DisplayNameAttribute() : this(string.Empty)
    {
    }

    public static readonly DisplayNameAttribute Default = new();
    public virtual string DisplayName => DisplayNameValue;
    protected string DisplayNameValue { get; set; } = displayName;
    public override bool Equals(object? obj) => obj is DisplayNameAttribute other && other.DisplayName == DisplayName;
    public override int GetHashCode() => DisplayName?.GetHashCode() ?? 0;
    public override bool IsDefaultAttribute() => Equals(Default);
}

[AttributeUsage(AttributeTargets.All)]
public class DescriptionAttribute(string description) : Attribute
{
    public DescriptionAttribute() : this(string.Empty)
    {
    }

    public static readonly DescriptionAttribute Default = new();
    public virtual string Description => DescriptionValue;
    protected string DescriptionValue { get; set; } = description;
    public override bool Equals(object? obj) => obj is DescriptionAttribute other && other.Description == Description;
    public override int GetHashCode() => Description?.GetHashCode() ?? 0;
    public override bool IsDefaultAttribute() => Equals(Default);
}

[AttributeUsage(AttributeTargets.All)]
public class CategoryAttribute(string category) : Attribute
{
    public static CategoryAttribute Action => field ??= new("Action");
    public static CategoryAttribute Appearance => field ??= new("Appearance");
    public static CategoryAttribute Asynchronous => field ??= new("Asynchronous");
    public static CategoryAttribute Behavior => field ??= new("Behavior");
    public static CategoryAttribute Data => field ??= new("Data");
    public static CategoryAttribute Default => field ??= new();
    public static CategoryAttribute Design => field ??= new("Design");
    public static CategoryAttribute DragDrop => field ??= new("DragDrop");
    public static CategoryAttribute Focus => field ??= new("Focus");
    public static CategoryAttribute Format => field ??= new("Format");
    public static CategoryAttribute Key => field ??= new("Key");
    public static CategoryAttribute Layout => field ??= new("Layout");
    public static CategoryAttribute Mouse => field ??= new("Mouse");
    public static CategoryAttribute WindowStyle => field ??= new("WindowStyle");

    private string? shown;

    public CategoryAttribute() : this("Default")
    {
    }

    public string Category => shown ??= GetLocalizedString(category) ?? category;

    protected virtual string? GetLocalizedString(string value) => value switch
    {
        "Default" => "Misc",
        "DragDrop" => "Drag Drop",
        "WindowStyle" => "Window Style",
        "Action" or "Appearance" or "Asynchronous" or "Behavior" or "Config" or "Data" or "DDE" or "Design" or "Focus" or "Font" or "Format"
            or "Key" or "Layout" or "List" or "Mouse" or "Position" or "Scale" or "Text" => value,
        _ => null,
    };

    public override bool Equals(object? obj) => obj is CategoryAttribute other && other.Category == Category;
    public override int GetHashCode() => Category?.GetHashCode() ?? 0;
    public override bool IsDefaultAttribute() => Category == Default.Category;
}

[AttributeUsage(AttributeTargets.All)]
public class DefaultValueAttribute : Attribute
{
    private object? kept;

    public DefaultValueAttribute(Type? type, string? value)
    {
        if (type == null) return;
        try
        {
            if (type.IsEnum && value != null) kept = Enum.Parse(type, value, true);
            else if (type == typeof(TimeSpan) && value != null) kept = TimeSpan.Parse(value);
            else kept = Convert.ChangeType(value, type, System.Globalization.CultureInfo.InvariantCulture);
        }
        catch
        {
            kept = Converted(type, value);
        }
    }

    public DefaultValueAttribute(char value) => kept = value;
    public DefaultValueAttribute(byte value) => kept = value;
    public DefaultValueAttribute(short value) => kept = value;
    public DefaultValueAttribute(int value) => kept = value;
    public DefaultValueAttribute(long value) => kept = value;
    public DefaultValueAttribute(float value) => kept = value;
    public DefaultValueAttribute(double value) => kept = value;
    public DefaultValueAttribute(bool value) => kept = value;
    public DefaultValueAttribute(string? value) => kept = value;
    public DefaultValueAttribute(object? value) => kept = value;
    public DefaultValueAttribute(sbyte value) => kept = value;
    public DefaultValueAttribute(ushort value) => kept = value;
    public DefaultValueAttribute(uint value) => kept = value;
    public DefaultValueAttribute(ulong value) => kept = value;

    public virtual object? Value => kept;
    protected void SetValue(object? value) => kept = value;
    public override bool Equals(object? obj) => ReferenceEquals(obj, this) || obj is DefaultValueAttribute other && Equals(Value, other.Value);
    public override int GetHashCode() => base.GetHashCode();

    /// <summary>What the type's own converter makes of the text, or null.</summary>
    private static object? Converted(Type type, string? value)
    {
        try
        {
            object? converter = Type.GetType("System.ComponentModel.TypeDescriptor, System.ComponentModel.TypeConverter")?.GetMethod("GetConverter", [typeof(Type)])?.Invoke(null, [type]);
            return converter?.GetType().GetMethod("ConvertFromInvariantString", [typeof(string)])?.Invoke(converter, [value]);
        }
        catch
        {
            return null;
        }
    }
}

[AttributeUsage(AttributeTargets.All)]
public sealed class BrowsableAttribute(bool browsable) : Attribute
{
    public static readonly BrowsableAttribute Yes = new(true);
    public static readonly BrowsableAttribute No = new(false);
    public static readonly BrowsableAttribute Default = Yes;
    public bool Browsable { get; } = browsable;
    public override bool Equals(object? obj) => obj is BrowsableAttribute other && other.Browsable == Browsable;
    public override int GetHashCode() => Browsable.GetHashCode();
    public override bool IsDefaultAttribute() => Equals(Default);
}

[AttributeUsage(AttributeTargets.All)]
public sealed class ReadOnlyAttribute(bool isReadOnly) : Attribute
{
    public static readonly ReadOnlyAttribute Yes = new(true);
    public static readonly ReadOnlyAttribute No = new(false);
    public static readonly ReadOnlyAttribute Default = No;
    public bool IsReadOnly { get; } = isReadOnly;
    public override bool Equals(object? obj) => obj is ReadOnlyAttribute other && other.IsReadOnly == IsReadOnly;
    public override int GetHashCode() => IsReadOnly.GetHashCode();
    public override bool IsDefaultAttribute() => IsReadOnly == Default.IsReadOnly;
}
