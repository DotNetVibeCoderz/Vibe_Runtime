using System.Collections;
using System.Reflection;
using System.Text.RegularExpressions;

// System.ComponentModel.DataAnnotations: the validation attributes, the
// display ones, and Validator. The messages are .NET's.
namespace System.ComponentModel.DataAnnotations;

public class ValidationResult
{
    public static readonly ValidationResult? Success;

    public ValidationResult(string? errorMessage) : this(errorMessage, null)
    {
    }

    public ValidationResult(string? errorMessage, IEnumerable<string>? memberNames)
    {
        ErrorMessage = errorMessage;
        MemberNames = memberNames ?? Array.Empty<string>();
    }

    protected ValidationResult(ValidationResult validationResult) : this(validationResult.ErrorMessage, validationResult.MemberNames)
    {
    }

    public IEnumerable<string> MemberNames { get; }
    public string? ErrorMessage { get; set; }

    public override string ToString() => ErrorMessage ?? "System.ComponentModel.DataAnnotations.ValidationResult";
}

public sealed class ValidationContext : IServiceProvider
{
    private readonly IServiceProvider? _services;
    private string? _displayName;

    public ValidationContext(object instance) : this(instance, null, null)
    {
    }

    public ValidationContext(object instance, IDictionary<object, object?>? items) : this(instance, null, items)
    {
    }

    public ValidationContext(object instance, IServiceProvider? serviceProvider, IDictionary<object, object?>? items)
    {
        ObjectInstance = instance ?? throw new ArgumentNullException(nameof(instance));
        _services = serviceProvider;
        Items = items ?? new Dictionary<object, object?>();
    }

    public ValidationContext(object instance, string displayName, IServiceProvider? serviceProvider, IDictionary<object, object?>? items) : this(instance, serviceProvider, items)
    {
        if (string.IsNullOrEmpty(displayName)) throw new ArgumentException("The value cannot be an empty string.", nameof(displayName));
        _displayName = displayName;
    }

    public void InitializeServiceProvider(Func<Type, object?> serviceProvider) => _asked = serviceProvider;
    private Func<Type, object?>? _asked;

    public object ObjectInstance { get; }
    public Type ObjectType => ObjectInstance.GetType();
    public string? MemberName { get; set; }
    public IDictionary<object, object?> Items { get; }

    public string DisplayName
    {
        get => _displayName ?? (MemberName is null ? ObjectType.Name : Validator.DisplayNameOf(ObjectType.GetProperty(MemberName), MemberName));
        set => _displayName = value;
    }

    public object? GetService(Type serviceType) => _asked != null ? _asked(serviceType) : _services?.GetService(serviceType);
}

public interface IValidatableObject
{
    IEnumerable<ValidationResult> Validate(ValidationContext validationContext);
}

public class ValidationException : Exception
{
    public ValidationException(ValidationResult validationResult, ValidationAttribute? validatingAttribute, object? value) : base(validationResult.ErrorMessage)
    {
        ValidationResult = validationResult;
        ValidationAttribute = validatingAttribute;
        Value = value;
    }

    public ValidationException(string? errorMessage) : base(errorMessage) => ValidationResult = new ValidationResult(errorMessage);

    public ValidationResult ValidationResult { get; }
    public ValidationAttribute? ValidationAttribute { get; }
    public object? Value { get; }
}

public abstract class ValidationAttribute : Attribute
{
    private readonly string _default;

    protected ValidationAttribute() : this("The field {0} is invalid.")
    {
    }

    protected ValidationAttribute(string errorMessage) => _default = errorMessage;

    protected ValidationAttribute(Func<string> errorMessageAccessor) => _default = errorMessageAccessor();

    public string? ErrorMessage { get; set; }
    public string? ErrorMessageResourceName { get; set; }
    public Type? ErrorMessageResourceType { get; set; }
    public virtual bool RequiresValidationContext => false;

    protected string ErrorMessageString
    {
        get
        {
            if (ErrorMessageResourceType is null || ErrorMessageResourceName is null) return ErrorMessage ?? _default;
            var property = ErrorMessageResourceType.GetProperty(ErrorMessageResourceName);
            return property?.GetValue(null) as string
                ?? throw new InvalidOperationException($"The resource type '{ErrorMessageResourceType}' has no static string property named '{ErrorMessageResourceName}'.");
        }
    }

    public virtual string FormatErrorMessage(string name) => string.Format(ErrorMessageString, name);

    /// <summary>An attribute overrides this or the overload with a context.</summary>
    public virtual bool IsValid(object? value) => IsValid(value, null!) is null;

    protected virtual ValidationResult? IsValid(object? value, ValidationContext validationContext)
    {
        if (IsValid(value)) return ValidationResult.Success;
        return new ValidationResult(FormatErrorMessage(validationContext.DisplayName), validationContext.MemberName is { } member ? new[] { member } : null);
    }

    public ValidationResult? GetValidationResult(object? value, ValidationContext validationContext)
    {
        var result = IsValid(value, validationContext);
        if (result is not null && string.IsNullOrEmpty(result.ErrorMessage))
            result = new ValidationResult(FormatErrorMessage(validationContext.DisplayName), result.MemberNames);
        return result;
    }

    public void Validate(object? value, string name)
    {
        if (!IsValid(value)) throw new ValidationException(new ValidationResult(FormatErrorMessage(name)), this, value);
    }

    public void Validate(object? value, ValidationContext validationContext)
    {
        if (GetValidationResult(value, validationContext) is { } result) throw new ValidationException(result, this, value);
    }

    internal static int? LengthOf(object? value) => value switch
    {
        null => null,
        string s => s.Length,
        Array a => a.Length,
        ICollection c => c.Count,
        IEnumerable e => Count(e),
        _ => null,
    };

    private static int Count(IEnumerable items)
    {
        var n = 0;
        foreach (var _ in items) n++;
        return n;
    }
}

[AttributeUsage(AttributeTargets.Property | AttributeTargets.Field | AttributeTargets.Parameter)]
public class RequiredAttribute : ValidationAttribute
{
    public RequiredAttribute() : base("The {0} field is required.")
    {
    }

    public bool AllowEmptyStrings { get; set; }

    public override bool IsValid(object? value) => value is not null && (AllowEmptyStrings || value is not string s || s.Trim().Length > 0);
}

[AttributeUsage(AttributeTargets.Property | AttributeTargets.Field | AttributeTargets.Parameter)]
public class StringLengthAttribute : ValidationAttribute
{
    public StringLengthAttribute(int maximumLength) : base("The field {0} must be a string with a maximum length of {1}.") => MaximumLength = maximumLength;

    public int MaximumLength { get; }
    public int MinimumLength { get; set; }

    public override bool IsValid(object? value) => value is not string s || (s.Length >= MinimumLength && s.Length <= MaximumLength);

    public override string FormatErrorMessage(string name) => string.Format(
        MinimumLength != 0 && ErrorMessage is null && ErrorMessageResourceName is null
            ? "The field {0} must be a string with a minimum length of {2} and a maximum length of {1}."
            : ErrorMessageString,
        name, MaximumLength, MinimumLength);
}

[AttributeUsage(AttributeTargets.Property | AttributeTargets.Field | AttributeTargets.Parameter)]
public class MaxLengthAttribute : ValidationAttribute
{
    public MaxLengthAttribute() : this(-1)
    {
    }

    public MaxLengthAttribute(int length) : base("The field {0} must be a string or array type with a maximum length of '{1}'.") => Length = length;

    public int Length { get; }

    public override bool IsValid(object? value) => Length < 0 || LengthOf(value) is not { } n || n <= Length;
    public override string FormatErrorMessage(string name) => string.Format(ErrorMessageString, name, Length);
}

[AttributeUsage(AttributeTargets.Property | AttributeTargets.Field | AttributeTargets.Parameter)]
public class MinLengthAttribute : ValidationAttribute
{
    public MinLengthAttribute(int length) : base("The field {0} must be a string or array type with a minimum length of '{1}'.") => Length = length;

    public int Length { get; }

    public override bool IsValid(object? value) => LengthOf(value) is not { } n || n >= Length;
    public override string FormatErrorMessage(string name) => string.Format(ErrorMessageString, name, Length);
}

[AttributeUsage(AttributeTargets.Property | AttributeTargets.Field | AttributeTargets.Parameter)]
public class LengthAttribute : ValidationAttribute
{
    public LengthAttribute(int minimumLength, int maximumLength)
        : base("The field {0} must be a string or collection type with a minimum length of '{1}' and maximum length of '{2}'.")
    {
        MinimumLength = minimumLength;
        MaximumLength = maximumLength;
    }

    public int MinimumLength { get; }
    public int MaximumLength { get; }

    public override bool IsValid(object? value) => LengthOf(value) is not { } n || (n >= MinimumLength && n <= MaximumLength);
    public override string FormatErrorMessage(string name) => string.Format(ErrorMessageString, name, MinimumLength, MaximumLength);
}

[AttributeUsage(AttributeTargets.Property | AttributeTargets.Field | AttributeTargets.Parameter)]
public class RangeAttribute : ValidationAttribute
{
    public RangeAttribute(int minimum, int maximum) : this(minimum, maximum, typeof(int))
    {
    }

    public RangeAttribute(double minimum, double maximum) : this(minimum, maximum, typeof(double))
    {
    }

    public RangeAttribute(Type type, string minimum, string maximum) : this(Parse(type, minimum), Parse(type, maximum), type)
    {
    }

    private RangeAttribute(object minimum, object maximum, Type type) : base("The field {0} must be between {1} and {2}.")
    {
        Minimum = minimum;
        Maximum = maximum;
        OperandType = type;
    }

    public object Minimum { get; }
    public object Maximum { get; }
    public Type OperandType { get; }
    public bool MinimumIsExclusive { get; set; }
    public bool MaximumIsExclusive { get; set; }
    public bool ParseLimitsInInvariantCulture { get; set; }
    public bool ConvertValueInInvariantCulture { get; set; }

    private static object Parse(Type type, string text)
    {
        if (type == typeof(DateTime)) return DateTime.Parse(text);
        if (type == typeof(DateOnly)) return DateOnly.Parse(text);
        if (type == typeof(TimeSpan)) return TimeSpan.Parse(text);
        if (type == typeof(bool)) return bool.Parse(text);
        if (type == typeof(decimal)) return decimal.Parse(text);
        if (type == typeof(int)) return int.Parse(text);
        if (type == typeof(long)) return long.Parse(text);
        if (type == typeof(double) || type == typeof(float)) return double.Parse(text);
        throw new InvalidOperationException($"RangeAttribute does not support {type}.");
    }

    public override bool IsValid(object? value)
    {
        if (value is null || value is string { Length: 0 }) return true;
        int low, high;
        try
        {
            switch (Minimum)
            {
                case int or long or double:
                    // One comparison for every primitive number; a decimal keeps its digits.
                    if (value is decimal m)
                    {
                        low = m.CompareTo(Convert.ToDecimal(Minimum));
                        high = m.CompareTo(Convert.ToDecimal(Maximum));
                        break;
                    }
                    var number = value is string text ? double.Parse(text) : Convert.ToDouble(value);
                    low = number.CompareTo(Convert.ToDouble(Minimum));
                    high = number.CompareTo(Convert.ToDouble(Maximum));
                    break;
                case decimal min:
                    var exact = value is string s ? decimal.Parse(s) : Convert.ToDecimal(value);
                    low = exact.CompareTo(min);
                    high = exact.CompareTo((decimal)Maximum);
                    break;
                case DateTime min:
                    var date = value is string d ? DateTime.Parse(d) : (DateTime)value;
                    low = date.CompareTo(min);
                    high = date.CompareTo((DateTime)Maximum);
                    break;
                case bool min:
                    var truth = value is string b ? bool.Parse(b) : (bool)value;
                    low = truth.CompareTo(min);
                    high = truth.CompareTo((bool)Maximum);
                    break;
                case DateOnly min:
                    var day = value is string o ? DateOnly.Parse(o) : (DateOnly)value;
                    low = day.CompareTo(min);
                    high = day.CompareTo((DateOnly)Maximum);
                    break;
                default:
                    var span = value is string t ? TimeSpan.Parse(t) : (TimeSpan)value;
                    low = span.CompareTo((TimeSpan)Minimum);
                    high = span.CompareTo((TimeSpan)Maximum);
                    break;
            }
        }
        catch (FormatException)
        {
            return false;
        }
        return (MinimumIsExclusive ? low > 0 : low >= 0) && (MaximumIsExclusive ? high < 0 : high <= 0);
    }

    public override string FormatErrorMessage(string name)
    {
        var message = ErrorMessageString;
        if (ErrorMessage is null && ErrorMessageResourceName is null && (MinimumIsExclusive || MaximumIsExclusive))
            message = "The field {0} must be between {1}" + (MinimumIsExclusive ? " exclusive" : "") + " and {2}" + (MaximumIsExclusive ? " exclusive." : ".");
        return string.Format(message, name, Minimum, Maximum);
    }
}

[AttributeUsage(AttributeTargets.Property | AttributeTargets.Field | AttributeTargets.Parameter)]
public class RegularExpressionAttribute : ValidationAttribute
{
    private Regex? _regex;

    public RegularExpressionAttribute(string pattern) : base("The field {0} must match the regular expression '{1}'.") => Pattern = pattern;

    public string Pattern { get; }
    public int MatchTimeoutInMilliseconds { get; set; } = 2000;

    public override bool IsValid(object? value)
    {
        var text = Convert.ToString(value);
        if (string.IsNullOrEmpty(text)) return true;
        _regex ??= new Regex(Pattern);
        var match = _regex.Match(text);
        return match.Success && match.Index == 0 && match.Length == text.Length;
    }

    public override string FormatErrorMessage(string name) => string.Format(ErrorMessageString, name, Pattern);
}

[AttributeUsage(AttributeTargets.Property)]
public class CompareAttribute : ValidationAttribute
{
    public CompareAttribute(string otherProperty) : base("'{0}' and '{1}' do not match.") => OtherProperty = otherProperty;

    public string OtherProperty { get; }
    public string? OtherPropertyDisplayName { get; private set; }
    public override bool RequiresValidationContext => true;

    protected override ValidationResult? IsValid(object? value, ValidationContext validationContext)
    {
        var other = validationContext.ObjectType.GetProperty(OtherProperty);
        if (other is null) return new ValidationResult($"Could not find a property named {OtherProperty}.");
        if (Equals(value, other.GetValue(validationContext.ObjectInstance))) return null;
        OtherPropertyDisplayName = Validator.DisplayNameOf(other, OtherProperty);
        return new ValidationResult(FormatErrorMessage(validationContext.DisplayName), validationContext.MemberName is { } member ? new[] { member } : null);
    }

    public override string FormatErrorMessage(string name) => string.Format(ErrorMessageString, name, OtherPropertyDisplayName ?? OtherProperty);
}

[AttributeUsage(AttributeTargets.Property | AttributeTargets.Field | AttributeTargets.Parameter)]
public class AllowedValuesAttribute : ValidationAttribute
{
    public AllowedValuesAttribute(params object?[] values) : base("The {0} field does not equal any of the values specified in AllowedValuesAttribute.") => Values = values;

    public object?[] Values { get; }

    public override bool IsValid(object? value) => Values.Any(v => Equals(v, value));
}

[AttributeUsage(AttributeTargets.Property | AttributeTargets.Field | AttributeTargets.Parameter)]
public class DeniedValuesAttribute : ValidationAttribute
{
    public DeniedValuesAttribute(params object?[] values) : base("The {0} field equals one of the values specified in DeniedValuesAttribute.") => Values = values;

    public object?[] Values { get; }

    public override bool IsValid(object? value) => !Values.Any(v => Equals(v, value));
}

/// <summary>Validates by calling a static method: <c>static ValidationResult? Check(T value[, ValidationContext context])</c>.</summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Property | AttributeTargets.Field | AttributeTargets.Parameter, AllowMultiple = true)]
public sealed class CustomValidationAttribute : ValidationAttribute
{
    public CustomValidationAttribute(Type validatorType, string method) : base("{0} is not valid.")
    {
        ValidatorType = validatorType;
        Method = method;
    }

    public Type ValidatorType { get; }
    public string Method { get; }

    protected override ValidationResult? IsValid(object? value, ValidationContext validationContext)
    {
        var method = ValidatorType.GetMethod(Method)
            ?? throw new InvalidOperationException($"The CustomValidationAttribute method '{Method}' does not exist in type '{ValidatorType.Name}' or is not public and static.");
        var arguments = method.GetParameters().Length == 2 ? new[] { value, validationContext } : new[] { value };
        return (ValidationResult?)method.Invoke(null, arguments);
    }
}

public enum DataType
{
    Custom, DateTime, Date, Time, Duration, PhoneNumber, Currency, Text, Html, MultilineText, EmailAddress, Password, Url, ImageUrl, CreditCard, PostalCode, Upload,
}

[AttributeUsage(AttributeTargets.Property | AttributeTargets.Field | AttributeTargets.Parameter | AttributeTargets.Method)]
public class DataTypeAttribute : ValidationAttribute
{
    public DataTypeAttribute(DataType dataType)
    {
        DataType = dataType;
        DisplayFormat = dataType switch
        {
            DataType.Date => new DisplayFormatAttribute { DataFormatString = "{0:d}", ApplyFormatInEditMode = true },
            DataType.Time => new DisplayFormatAttribute { DataFormatString = "{0:t}", ApplyFormatInEditMode = true },
            DataType.Currency => new DisplayFormatAttribute { DataFormatString = "{0:C}" },
            _ => null,
        };
    }

    public DataTypeAttribute(string customDataType)
    {
        DataType = DataType.Custom;
        CustomDataType = customDataType;
    }

    private protected DataTypeAttribute(DataType dataType, string message) : base(message)
    {
        DataType = dataType;
        DisplayFormat = dataType switch
        {
            DataType.Date => new DisplayFormatAttribute { DataFormatString = "{0:d}", ApplyFormatInEditMode = true },
            DataType.Time => new DisplayFormatAttribute { DataFormatString = "{0:t}", ApplyFormatInEditMode = true },
            DataType.Currency => new DisplayFormatAttribute { DataFormatString = "{0:C}" },
            _ => null,
        };
    }

    public DataType DataType { get; }
    public string? CustomDataType { get; }
    public DisplayFormatAttribute? DisplayFormat { get; protected set; }

    public virtual string GetDataTypeName() => CustomDataType ?? DataType.ToString();
    public override bool IsValid(object? value) => true;
}

public sealed class EmailAddressAttribute : DataTypeAttribute
{
    public EmailAddressAttribute() : base(DataType.EmailAddress, "The {0} field is not a valid e-mail address.")
    {
    }

    public override bool IsValid(object? value)
    {
        if (value is null) return true;
        if (value is not string text || text.IndexOf('\r') >= 0 || text.IndexOf('\n') >= 0) return false;
        // .NET's rule: one @, not at either end.
        var at = text.IndexOf('@');
        return at > 0 && at != text.Length - 1 && at == text.LastIndexOf('@');
    }
}

public sealed class PhoneAttribute : DataTypeAttribute
{
    public PhoneAttribute() : base(DataType.PhoneNumber, "The {0} field is not a valid phone number.")
    {
    }

    public override bool IsValid(object? value)
    {
        if (value is null) return true;
        if (value is not string text) return false;
        text = text.Replace("+", string.Empty).TrimEnd();
        foreach (var mark in new[] { "extension", "ext.", "ext", "x" })
        {
            var at = text.LastIndexOf(mark, StringComparison.OrdinalIgnoreCase);
            if (at < 0) continue;
            var extension = text.Substring(at + mark.Length).TrimStart();
            if (extension.Length > 0 && extension.All(char.IsDigit))
            {
                text = text.Substring(0, at);
                break;
            }
        }
        return text.Any(char.IsDigit) && text.All(c => char.IsDigit(c) || char.IsWhiteSpace(c) || "-.()".IndexOf(c) >= 0);
    }
}

public sealed class UrlAttribute : DataTypeAttribute
{
    public UrlAttribute() : base(DataType.Url, "The {0} field is not a valid fully-qualified http, https, or ftp URL.")
    {
    }

    public override bool IsValid(object? value) => value is null || (value is string s
        && (s.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || s.StartsWith("https://", StringComparison.OrdinalIgnoreCase) || s.StartsWith("ftp://", StringComparison.OrdinalIgnoreCase)));
}

public sealed class CreditCardAttribute : DataTypeAttribute
{
    public CreditCardAttribute() : base(DataType.CreditCard, "The {0} field is not a valid credit card number.")
    {
    }

    public override bool IsValid(object? value)
    {
        if (value is null) return true;
        if (value is not string text) return false;
        var sum = 0;
        var even = false;
        var digits = 0;
        for (var i = text.Length - 1; i >= 0; i--)
        {
            var c = text[i];
            if (c is '-' or ' ') continue;
            if (c is < '0' or > '9') return false;
            digits++;
            var n = (c - '0') * (even ? 2 : 1);
            sum += n > 9 ? n - 9 : n;
            even = !even;
        }
        return digits > 0 && sum % 10 == 0;
    }
}

public sealed class EnumDataTypeAttribute : DataTypeAttribute
{
    public EnumDataTypeAttribute(Type enumType) : base("Enumeration") => EnumType = enumType;

    public Type EnumType { get; }

    public override bool IsValid(object? value) =>
        value is null || (value is string s ? s.Length == 0 || Enum.GetNames(EnumType).Contains(s) : Enum.IsDefined(EnumType, value));
}

public sealed class FileExtensionsAttribute : DataTypeAttribute
{
    public FileExtensionsAttribute() : base(DataType.Upload, "The {0} field only accepts files with the following extensions: {1}")
    {
    }

    public string Extensions { get; set; } = "png,jpg,jpeg,gif";

    private string[] Allowed => Extensions.Replace(" ", "").Replace(".", "").ToLowerInvariant().Split(',').Select(e => "." + e).ToArray();

    public override bool IsValid(object? value) => value is null || (value is string s && Allowed.Any(e => s.ToLowerInvariant().EndsWith(e)));
    public override string FormatErrorMessage(string name) => string.Format(ErrorMessageString, name, string.Join(", ", Allowed));
}

// ── attributes that describe rather than check ──────────────────────────────

[AttributeUsage(AttributeTargets.Class | AttributeTargets.Property | AttributeTargets.Field | AttributeTargets.Parameter | AttributeTargets.Method)]
public sealed class DisplayAttribute : Attribute
{
    private int? _order;
    private bool? _generate;
    private bool? _filter;

    public string? Name { get; set; }
    public string? ShortName { get; set; }
    public string? Description { get; set; }
    public string? Prompt { get; set; }
    public string? GroupName { get; set; }
    public Type? ResourceType { get; set; }
    public int Order { get => _order ?? throw new InvalidOperationException("Order has not been set."); set => _order = value; }
    public bool AutoGenerateField { get => _generate ?? throw new InvalidOperationException("AutoGenerateField has not been set."); set => _generate = value; }
    public bool AutoGenerateFilter { get => _filter ?? throw new InvalidOperationException("AutoGenerateFilter has not been set."); set => _filter = value; }

    private string? Text(string? value) =>
        ResourceType is null || value is null ? value : ResourceType.GetProperty(value)?.GetValue(null) as string ?? value;

    public string? GetName() => Text(Name);
    public string? GetShortName() => Text(ShortName) ?? GetName();
    public string? GetDescription() => Text(Description);
    public string? GetPrompt() => Text(Prompt);
    public string? GetGroupName() => Text(GroupName);
    public int? GetOrder() => _order;
    public bool? GetAutoGenerateField() => _generate;
    public bool? GetAutoGenerateFilter() => _filter;
}

[AttributeUsage(AttributeTargets.Property | AttributeTargets.Field)]
public class DisplayFormatAttribute : Attribute
{
    public bool ApplyFormatInEditMode { get; set; }
    public bool ConvertEmptyStringToNull { get; set; } = true;
    public string? DataFormatString { get; set; }
    public bool HtmlEncode { get; set; } = true;
    public string? NullDisplayText { get; set; }
}

[AttributeUsage(AttributeTargets.Property | AttributeTargets.Field)]
public sealed class KeyAttribute : Attribute
{
}

[AttributeUsage(AttributeTargets.Property | AttributeTargets.Field)]
public sealed class EditableAttribute(bool allowEdit) : Attribute
{
    public bool AllowEdit { get; } = allowEdit;
    public bool AllowInitialValue { get; set; } = allowEdit;
}

[AttributeUsage(AttributeTargets.Property | AttributeTargets.Field)]
public sealed class ScaffoldColumnAttribute(bool scaffold) : Attribute
{
    public bool Scaffold { get; } = scaffold;
}

[AttributeUsage(AttributeTargets.Property)]
public sealed class ConcurrencyCheckAttribute : Attribute
{
}

[AttributeUsage(AttributeTargets.Property)]
public sealed class TimestampAttribute : Attribute
{
}

public static class Validator
{
    /// <summary>What a message calls a member: its [Display] name, or its own.</summary>
    internal static string DisplayNameOf(PropertyInfo? property, string name)
    {
        if (property is null) return name;
        foreach (var attribute in property.GetCustomAttributes(true))
            if (attribute is DisplayAttribute display && display.GetName() is { } shown) return shown;
        return name;
    }

    private static bool Check(object? value, ValidationContext context, ICollection<ValidationResult>? results, IEnumerable<ValidationAttribute> attributes, bool stopAtFirst)
    {
        var all = attributes.ToList();
        // [Required] speaks first and alone: the rest have nothing to check.
        foreach (var required in all.OfType<RequiredAttribute>())
        {
            if (required.GetValidationResult(value, context) is not { } missing) continue;
            results?.Add(missing);
            return false;
        }
        var ok = true;
        foreach (var attribute in all)
        {
            if (attribute is RequiredAttribute || attribute.GetValidationResult(value, context) is not { } result) continue;
            ok = false;
            results?.Add(result);
            if (stopAtFirst || results is null) return false;
        }
        return ok;
    }

    private static ValidationContext For(ValidationContext parent, string member) => new(parent.ObjectInstance, parent, parent.Items) { MemberName = member };

    public static bool TryValidateProperty(object? value, ValidationContext validationContext, ICollection<ValidationResult>? validationResults)
    {
        var name = validationContext.MemberName ?? throw new ArgumentException("The context has no MemberName.");
        var property = validationContext.ObjectType.GetProperty(name)
            ?? throw new ArgumentException($"The type '{validationContext.ObjectType.Name}' does not contain a public property named '{name}'.");
        return Check(value, validationContext, validationResults, property.GetCustomAttributes(true).OfType<ValidationAttribute>(), false);
    }

    public static bool TryValidateObject(object instance, ValidationContext validationContext, ICollection<ValidationResult>? validationResults) =>
        TryValidateObject(instance, validationContext, validationResults, false);

    public static bool TryValidateObject(object instance, ValidationContext validationContext, ICollection<ValidationResult>? validationResults, bool validateAllProperties)
    {
        if (instance != validationContext.ObjectInstance)
            throw new ArgumentException("The instance provided must match the ObjectInstance on the ValidationContext supplied.", nameof(instance));
        var ok = true;
        foreach (var property in instance.GetType().GetProperties())
        {
            if (!property.CanRead || property.GetIndexParameters().Length > 0) continue;
            var attributes = property.GetCustomAttributes(true).OfType<ValidationAttribute>();
            if (!validateAllProperties) attributes = attributes.OfType<RequiredAttribute>();
            var list = attributes.ToList();
            if (list.Count == 0) continue;
            if (Check(property.GetValue(instance), For(validationContext, property.Name), validationResults, list, false)) continue;
            ok = false;
            if (validationResults is null) return false;
        }
        // As on .NET: the object's own checks run only once its properties are right.
        if (!ok) return false;
        ok = Check(instance, validationContext, validationResults, instance.GetType().GetCustomAttributes(true).OfType<ValidationAttribute>(), false);
        if (!ok || instance is not IValidatableObject self) return ok;
        foreach (var result in self.Validate(validationContext))
        {
            if (result is null) continue;
            ok = false;
            validationResults?.Add(result);
        }
        return ok;
    }

    public static bool TryValidateValue(object? value, ValidationContext validationContext, ICollection<ValidationResult>? validationResults, IEnumerable<ValidationAttribute> validationAttributes) =>
        Check(value, validationContext, validationResults, validationAttributes, false);

    public static void ValidateProperty(object? value, ValidationContext validationContext)
    {
        var results = new List<ValidationResult>();
        if (!TryValidateProperty(value, validationContext, results)) throw new ValidationException(results[0], null, value);
    }

    public static void ValidateObject(object instance, ValidationContext validationContext) => ValidateObject(instance, validationContext, false);

    public static void ValidateObject(object instance, ValidationContext validationContext, bool validateAllProperties)
    {
        var results = new List<ValidationResult>();
        if (!TryValidateObject(instance, validationContext, results, validateAllProperties)) throw new ValidationException(results[0], null, instance);
    }
}

[AttributeUsage(AttributeTargets.Class)]
public class DisplayColumnAttribute : Attribute
{
    public DisplayColumnAttribute(string displayColumn) : this(displayColumn, null, false) { }
    public DisplayColumnAttribute(string displayColumn, string? sortColumn) : this(displayColumn, sortColumn, false) { }
    public DisplayColumnAttribute(string displayColumn, string? sortColumn, bool sortDescending) => (DisplayColumn, SortColumn, SortDescending) = (displayColumn, sortColumn, sortDescending);
    public string DisplayColumn { get; }
    public string? SortColumn { get; }
    public bool SortDescending { get; }
}

[AttributeUsage(AttributeTargets.Property | AttributeTargets.Field, AllowMultiple = true)]
public class UIHintAttribute : Attribute
{
    public UIHintAttribute(string uiHint) : this(uiHint, null, null) { }
    public UIHintAttribute(string uiHint, string? presentationLayer) : this(uiHint, presentationLayer, null) { }
    public UIHintAttribute(string uiHint, string? presentationLayer, params object?[]? controlParameters)
    {
        (UIHint, PresentationLayer) = (uiHint, presentationLayer);
        var given = controlParameters ?? Array.Empty<object?>();
        if (given.Length % 2 != 0) throw new InvalidOperationException("The number of control parameters must be even.");
        for (int i = 0; i < given.Length; i += 2) ControlParameters.Add((string)given[i]!, given[i + 1]);
    }
    public string UIHint { get; }
    public string? PresentationLayer { get; }
    public IDictionary<string, object?> ControlParameters { get; } = new Dictionary<string, object?>();
    public override bool Equals(object? obj) => obj is UIHintAttribute o && o.UIHint == UIHint && o.PresentationLayer == PresentationLayer;
    public override int GetHashCode() => (UIHint ?? "").GetHashCode();
}
