using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Mvc.ModelBinding.Metadata;

namespace BuildingOperations.Shared;

public static class RequestValidation
{
    public static IReadOnlyDictionary<string, string> Messages { get; } = new Dictionary<string, string>
    {
        ["required"] = "Enter a value.",
        ["invalid"] = "Enter a valid value.",
        ["email"] = "Enter a valid email address.",
        ["phone"] = "Enter a valid phone number.",
        ["minLength"] = "Use at least {1} characters.",
        ["maxLength"] = "Use at most {1} characters.",
        ["minItems"] = "Use at least {1} items.",
        ["maxItems"] = "Use at most {1} items.",
        ["range"] = "Enter a value between {1} and {2}.",
        ["minimum"] = "Enter a value greater than or equal to {1}.",
        ["maximum"] = "Enter a value less than or equal to {1}.",
        ["step"] = "Enter a value in increments of {1}.",
        ["pattern"] = "Enter a value in the required format."
    };
}

internal sealed class RequestValidationMetadataProvider : IValidationMetadataProvider
{
    public void CreateValidationMetadata(ValidationMetadataProviderContext context)
    {
        var validators = context.ValidationMetadata.ValidatorMetadata;
        foreach (var attribute in validators.OfType<ValidationAttribute>().ToArray())
        {
            var defaultMessage = attribute switch
            {
                EmailAddressAttribute => new EmailAddressAttribute().ErrorMessage,
                PhoneAttribute => new PhoneAttribute().ErrorMessage,
                _ => null
            };
            if (attribute.ErrorMessage != defaultMessage || attribute.ErrorMessageResourceName != null)
                continue;
            if (attribute is StringLengthAttribute length)
            {
                validators.Remove(attribute);
                if (length.MinimumLength > 0)
                    validators.Add(new MinLengthAttribute(length.MinimumLength)
                    { ErrorMessage = RequestValidation.Messages["minLength"] });
                validators.Add(new MaxLengthAttribute(length.MaximumLength)
                { ErrorMessage = RequestValidation.Messages["maxLength"] });
                continue;
            }
            var message = attribute switch
            {
                RequiredAttribute => "required",
                EmailAddressAttribute => "email",
                PhoneAttribute => "phone",
                RangeAttribute => "range",
                RegularExpressionAttribute => "pattern",
                MinLengthAttribute => context.Key.ModelType == typeof(string) ? "minLength" : "minItems",
                MaxLengthAttribute => context.Key.ModelType == typeof(string) ? "maxLength" : "maxItems",
                _ => null
            };
            if (message != null)
                attribute.ErrorMessage = RequestValidation.Messages[message];
        }
    }
}
