using System.ComponentModel.DataAnnotations;
using ITKnowledgeBase.Models;

namespace Tests;

// The Queue form's empty Request type says "Title is required." like the other forms.
public class L14Tests
{
    [Fact]
    public void Empty_request_type_says_title_is_required()
    {
        var item = new Request { Title = "", Category = "Access" };
        var results = new List<ValidationResult>();

        Validator.TryValidateObject(item, new ValidationContext(item), results, validateAllProperties: true);

        Assert.Contains(results, r => r.ErrorMessage == "Title is required.");
    }
}
