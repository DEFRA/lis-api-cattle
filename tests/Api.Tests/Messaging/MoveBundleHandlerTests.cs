// <copyright file="MoveBundleHandlerTests.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Lis.Api.Tests.Messaging;

using System.Xml.Linq;
using Defra.Lis.Api.Cts;
using Defra.Lis.Api.Messaging;
using Defra.Lis.Api.Models.Requests;
using Defra.Livestock.Sdk.Core.Exceptions;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

public class MoveBundleHandlerTests
{
    private readonly Mock<ICtsWebClient> cts = new();
    private readonly FixedTimeProvider clock = new(new DateTimeOffset(2026, 12, 10, 10, 0, 0, TimeSpan.Zero));

    [Fact]
    public async Task HandleAsync_SendsTheMovementRequestAndReturnsSent()
    {
        string? operation = null;
        string? payload = null;
        cts.Setup(c => c.SubmitAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .Callback<string, string, CancellationToken>((o, p, _) => (operation, payload) = (o, p))
            .ReturnsAsync(CtsSubmitResult.Accepted(123456));
        var message = Message();

        var outcome = await CreateHandler().HandleAsync(message, TestContext.Current.CancellationToken);

        Assert.Equal(MoveBundleOutcome.Sent, outcome);
        Assert.Equal(CtsMovementRequestBuilder.Operation, operation);
        Assert.NotNull(payload);
        var document = XElement.Parse(payload);
        var ns = CtsMovementRequestBuilder.Namespace;
        Assert.Equal(message.SubmissionId.ToString("D"), document.Element(ns + "Moves")?.Attribute("TxnId")?.Value);
        Assert.Equal("2026-12-10T10:00:00Z", document.Attribute("RequestTimeStamp")?.Value);
        var mov = Assert.Single(document.Descendants(ns + "Mov"));
        Assert.Equal("off", mov.Attribute("MType")?.Value);
    }

    [Fact]
    public async Task HandleAsync_WhenCtsAlreadyHasTheTransaction_ReturnsAlreadySubmitted()
    {
        cts.Setup(c => c.SubmitAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(CtsSubmitResult.Failed(CtsSubmitResult.AlreadySubmittedExNum, "Request rejected (submitted already)", isTransient: false));

        var outcome = await CreateHandler().HandleAsync(Message(), TestContext.Current.CancellationToken);

        Assert.Equal(MoveBundleOutcome.AlreadySubmitted, outcome);
    }

    [Fact]
    public async Task HandleAsync_WhenCtsRejectsTheRequest_ReturnsRejected()
    {
        cts.Setup(c => c.SubmitAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(CtsSubmitResult.Failed("CTWS808", "Request rejected (invalid XML)", isTransient: false));

        var outcome = await CreateHandler().HandleAsync(Message(), TestContext.Current.CancellationToken);

        Assert.Equal(MoveBundleOutcome.Rejected, outcome);
    }

    [Fact]
    public async Task HandleAsync_WhenCtsIsUnavailable_ThrowsSoTheMessageIsRetried()
    {
        cts.Setup(c => c.SubmitAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(CtsSubmitResult.Failed(CtsSubmitResult.UnavailableCode, "timeout", isTransient: true));

        await Assert.ThrowsAsync<ServiceUnavailableException>(() =>
            CreateHandler().HandleAsync(Message(), TestContext.Current.CancellationToken));
    }

    internal static MoveBundleMessage Message() => new()
    {
        SubmissionId = Guid.NewGuid(),
        CorrelationId = "corr-1061",
        AcceptedAt = DateTimeOffset.UtcNow,
        Bundle = new MoveBundleRequest
        {
            ClientReference = "MOV-1061",
            Holding = new HoldingRequest { Cph = "10/081/1234" },
            SubmittedBy = "system",
            Direction = "off",
            Animals = [new AnimalMoveRequest { EarTag = "UK 12 3456 100003", DateOfMove = new DateOnly(2026, 11, 1) }],
        },
    };

    private MoveBundleHandler CreateHandler() => new(cts.Object, clock, NullLogger<MoveBundleHandler>.Instance);

    private sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
