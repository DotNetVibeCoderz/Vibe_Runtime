using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using System.Linq;

namespace Conformance;

// System.ComponentModel.DataAnnotations (managed/RustBCL.Annotations): the
// attributes are evaluated, with .NET's messages. Expected values were
// produced by dotnet.
static partial class Program
{
    sealed class Signup : IValidatableObject
    {
        [Required, StringLength(8, MinimumLength = 3)]
        public string Name { get; set; }

        [Range(1, 10)]
        public int Count { get; set; }

        [Range(typeof(decimal), "0.5", "99.5"), Display(Name = "Unit price")]
        public decimal Price { get; set; }

        [EmailAddress, DisplayName("E-mail")]
        public string Mail { get; set; }

        [RegularExpression("[A-Z]{2}[0-9]+", ErrorMessage = "{0} looks like AB123")]
        public string Code { get; set; }

        [MinLength(1), MaxLength(2)]
        public List<string> Tags { get; set; } = new();

        [Compare(nameof(Name))]
        public string Again { get; set; }

        public int Seats { get; set; }

        public IEnumerable<ValidationResult> Validate(ValidationContext context)
        {
            if (Seats % 2 == 1) yield return new ValidationResult("Seats must be even", new[] { nameof(Seats) });
        }
    }

    static string Validated(object model)
    {
        var results = new List<ValidationResult>();
        bool ok = Validator.TryValidateObject(model, new ValidationContext(model), results, true);
        return ok + ":" + string.Join(";", results.Select(r => string.Join(",", r.MemberNames) + "=" + r.ErrorMessage));
    }

    static void AnnotationChecks()
    {
        CheckStr("DataAnnotations: a valid model",
            Validated(new Signup { Name = "Budi", Again = "Budi", Count = 2, Price = 1.5m, Tags = { "x" } }),
            "True:");
        CheckStr("DataAnnotations: an empty model",
            Validated(new Signup()),
            "False:Name=The Name field is required.;Count=The field Count must be between 1 and 10.;Price=The field Unit price must be between 0.5 and 99.5.;Tags=The field Tags must be a string or array type with a minimum length of '1'.");
        CheckStr("DataAnnotations: every rule broken",
            Validated(new Signup { Name = "ab", Count = 11, Price = 100m, Mail = "@x", Code = "ab", Tags = { "1", "2", "3" }, Again = "zz", Seats = 3 }),
            "False:Name=The field Name must be a string with a minimum length of 3 and a maximum length of 8.;Count=The field Count must be between 1 and 10.;Price=The field Unit price must be between 0.5 and 99.5.;Mail=The Mail field is not a valid e-mail address.;Code=Code looks like AB123;Tags=The field Tags must be a string or array type with a maximum length of '2'.;Again='Again' and 'Name' do not match.");
        CheckStr("DataAnnotations: IValidatableObject once the properties pass",
            Validated(new Signup { Name = "Budi", Again = "Budi", Count = 2, Price = 1.5m, Tags = { "x" }, Seats = 3 }),
            "False:Seats=Seats must be even");
        var required = new RequiredAttribute();
        var context = new ValidationContext(new object()) { DisplayName = "F" };
        CheckStr("DataAnnotations: one attribute",
            $"{required.IsValid(null)}|{required.IsValid("x")}|{new RangeAttribute(1.5, 2.5).IsValid(2.6)}|{required.GetValidationResult(null, context)?.ErrorMessage}",
            "False|True|False|The F field is required.");
        try
        {
            Validator.ValidateObject(new Signup(), new ValidationContext(new Signup()));
            Check("DataAnnotations: a context for another instance", false);
        }
        catch (ArgumentException) { Check("DataAnnotations: a context for another instance", true); }
    }
}
