// <copyright file="LuisRequestExceptionTests.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Api.Tests.Luis;

using System.Net;
using Defra.Livestock.Integrations.Luis;

public class LuisRequestExceptionTests
{
    [Fact]
    public void WithoutDetails_HasNoStatus()
    {
        var error = new LuisRequestException();

        error.StatusCode.ShouldBeNull();
        error.InnerException.ShouldBeNull();
    }

    [Fact]
    public void WithACause_KeepsItAndHasNoStatus()
    {
        var cause = new HttpRequestException("refused");

        var error = new LuisRequestException("LUIS could not be reached.", cause);

        error.Message.ShouldBe("LUIS could not be reached.");
        error.InnerException.ShouldBeSameAs(cause);
        error.StatusCode.ShouldBeNull();
    }

    [Fact]
    public void WithAStatus_KeepsIt()
    {
        var error = new LuisRequestException("LUIS answered 404.", HttpStatusCode.NotFound);

        error.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }
}
