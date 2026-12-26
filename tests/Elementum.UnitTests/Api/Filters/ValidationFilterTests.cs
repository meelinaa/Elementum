using Elementum.Api.Filters;
using FluentValidation;
using FluentValidation.Results;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Routing;
using Moq;

namespace Elementum.UnitTests.Api.Filters;

public class ValidationFilterTests
{
    // [R]IGHT-BICEP: valid models pass through the filter and invoke the next delegate
    [Fact]
    public async Task OnActionExecutionAsync_WhenModelIsValid_InvokesNext()
    {
        // Arrange
        var validatorMock = new Mock<IValidator<TestValidationModel>>();
        validatorMock.Setup(v => v.ValidateAsync(It.IsAny<ValidationContext<object>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ValidationResult());

        var serviceProviderMock = new Mock<IServiceProvider>();
        serviceProviderMock.Setup(sp => sp.GetService(typeof(IValidator<TestValidationModel>)))
            .Returns(validatorMock.Object);

        var filter = new ValidationFilter(serviceProviderMock.Object);
        var context = CreateActionExecutingContext(new Dictionary<string, object?>
        {
            ["request"] = new TestValidationModel { Name = "Valid" }
        });

        var nextCalled = false;
        ActionExecutionDelegate next = () =>
        {
            nextCalled = true;
            return Task.FromResult(new ActionExecutedContext(context, new List<IFilterMetadata>(), new object()));
        };

        // Act
        await filter.OnActionExecutionAsync(context, next);

        // Assert
        Assert.True(nextCalled);
        Assert.Null(context.Result);
    }

    // RIGHT-BIC[E]P: validation failure short-circuits execution with HTTP 400 ValidationProblemDetails
    [Fact]
    public async Task OnActionExecutionAsync_WhenValidationFails_ReturnsBadRequestProblemDetails()
    {
        // Arrange
        var failures = new List<ValidationFailure>
        {
            new("Symbol", "The Symbol field is required.")
        };
        var validatorMock = new Mock<IValidator<TestValidationModel>>();
        validatorMock.Setup(v => v.ValidateAsync(It.IsAny<ValidationContext<object>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ValidationResult(failures));

        var serviceProviderMock = new Mock<IServiceProvider>();
        serviceProviderMock.Setup(sp => sp.GetService(typeof(IValidator<TestValidationModel>)))
            .Returns(validatorMock.Object);

        var filter = new ValidationFilter(serviceProviderMock.Object);
        var context = CreateActionExecutingContext(new Dictionary<string, object?>
        {
            ["request"] = new TestValidationModel()
        });

        var nextCalled = false;
        ActionExecutionDelegate next = () =>
        {
            nextCalled = true;
            return Task.FromResult(new ActionExecutedContext(context, new List<IFilterMetadata>(), new object()));
        };

        // Act
        await filter.OnActionExecutionAsync(context, next);

        // Assert
        Assert.False(nextCalled);
        var badRequest = Assert.IsType<BadRequestObjectResult>(context.Result);
        var problem = Assert.IsType<ValidationProblemDetails>(badRequest.Value);
        Assert.Equal(StatusCodes.Status400BadRequest, problem.Status);
        Assert.Equal("One or more validation errors occurred.", problem.Title);
        Assert.Equal("https://tools.ietf.org/html/rfc7231#section-6.5.1", problem.Type);
        Assert.True(problem.Errors.ContainsKey("Symbol"));
        Assert.Equal("The Symbol field is required.", problem.Errors["Symbol"][0]);
    }

    // RIGHT-BIC[E]P: a value that could not be converted is an error, not a reason to use the default value silently
    [Theory]
    [InlineData("The value 'abc' is not valid for Skip.", "The value 'abc' is not valid for Skip.")]
    [InlineData("", "The value is invalid.")]
    public async Task OnActionExecutionAsync_WhenModelBindingFailed_ReturnsBadRequestProblemDetails(
        string error, string expectedMessage)
    {
        // Arrange
        var filter = new ValidationFilter(Mock.Of<IServiceProvider>());
        var context = CreateActionExecutingContext(new Dictionary<string, object?>());
        context.ModelState.SetModelValue("Skip", "abc", "abc");
        context.ModelState.AddModelError("Skip", error);
        context.ModelState.SetModelValue("Take", "10", "10"); // Valid, so it must not be listed

        // Act
        await filter.OnActionExecutionAsync(context, () => throw new InvalidOperationException("Must not be called."));

        // Assert
        var badRequest = Assert.IsType<BadRequestObjectResult>(context.Result);
        var problem = Assert.IsType<ValidationProblemDetails>(badRequest.Value);
        Assert.Equal((StatusCodes.Status400BadRequest, "/api/v1/test"), (problem.Status, problem.Instance));
        var (field, messages) = Assert.Single(problem.Errors);
        Assert.Equal(("Skip", expectedMessage), (field, Assert.Single(messages)));
    }

    // RIGHT-BIC[E]P: the response contains the problems of all arguments, and all problems of the same value
    [Fact]
    public async Task OnActionExecutionAsync_WhenThereAreSeveralProblems_ReturnsAllOfThem()
    {
        // Arrange
        var validator = new Mock<IValidator<TestValidationModel>>();
        validator.SetupSequence(v => v.ValidateAsync(It.IsAny<ValidationContext<object>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ValidationResult([new ValidationFailure("Symbol", "first"), new ValidationFailure("Symbol", "second")]))
            .ReturnsAsync(new ValidationResult([new ValidationFailure("Currency", "third")]));
        var services = new Mock<IServiceProvider>();
        services.Setup(s => s.GetService(typeof(IValidator<TestValidationModel>))).Returns(validator.Object);

        var filter = new ValidationFilter(services.Object);
        var context = CreateActionExecutingContext(new Dictionary<string, object?>
        {
            ["route"] = new TestValidationModel(),
            ["query"] = new TestValidationModel()
        });
        context.ModelState.AddModelError("Skip", "not converted");

        // Act
        await filter.OnActionExecutionAsync(context, () => throw new InvalidOperationException("Must not be called."));

        // Assert
        var problem = Assert.IsType<ValidationProblemDetails>(Assert.IsType<BadRequestObjectResult>(context.Result).Value);
        Assert.Equal(
            ["Skip: not converted", "Symbol: first, second", "Currency: third"],
            problem.Errors.Select(error => $"{error.Key}: {string.Join(", ", error.Value)}"));
    }

    // RIGHT-[B]ICEP: null arguments are skipped gracefully without throwing NullReferenceException
    [Fact]
    public async Task OnActionExecutionAsync_WhenArgumentIsNull_InvokesNextWithoutError()
    {
        // Arrange
        var serviceProviderMock = new Mock<IServiceProvider>();
        var filter = new ValidationFilter(serviceProviderMock.Object);
        var context = CreateActionExecutingContext(new Dictionary<string, object?>
        {
            ["request"] = null
        });

        var nextCalled = false;
        ActionExecutionDelegate next = () =>
        {
            nextCalled = true;
            return Task.FromResult(new ActionExecutedContext(context, new List<IFilterMetadata>(), new object()));
        };

        // Act
        await filter.OnActionExecutionAsync(context, next);

        // Assert
        Assert.True(nextCalled);
        Assert.Null(context.Result);
    }

    // RIGHT-[B]ICEP: arguments without registered validators pass through to next delegate
    [Fact]
    public async Task OnActionExecutionAsync_WhenNoValidatorRegistered_InvokesNext()
    {
        // Arrange
        var serviceProviderMock = new Mock<IServiceProvider>();
        serviceProviderMock.Setup(sp => sp.GetService(It.IsAny<Type>())).Returns((object?)null);

        var filter = new ValidationFilter(serviceProviderMock.Object);
        var context = CreateActionExecutingContext(new Dictionary<string, object?>
        {
            ["unvalidatedParam"] = new object()
        });

        var nextCalled = false;
        ActionExecutionDelegate next = () =>
        {
            nextCalled = true;
            return Task.FromResult(new ActionExecutedContext(context, new List<IFilterMetadata>(), new object()));
        };

        // Act
        await filter.OnActionExecutionAsync(context, next);

        // Assert
        Assert.True(nextCalled);
        Assert.Null(context.Result);
    }

    private static ActionExecutingContext CreateActionExecutingContext(IDictionary<string, object?> actionArguments)
    {
        var httpContext = new DefaultHttpContext();
        httpContext.Request.Path = "/api/v1/test";
        var actionContext = new ActionContext(httpContext, new RouteData(), new ActionDescriptor());
        return new ActionExecutingContext(
            actionContext,
            new List<IFilterMetadata>(),
            actionArguments,
            new object());
    }
}

public class TestValidationModel
{
    public string Name { get; set; } = string.Empty;
}
