// <copyright file="MoveBundleMessage.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Api.Messaging.Move;

using Defra.Livestock.Api.Models.Requests;

/// <summary>
/// The message that carries an accepted move bundle to <see cref="MoveBundleMessageHandler"/> over SQS.
/// </summary>
public sealed class MoveBundleMessage
{
    /// <summary>The message type written on the envelope. Versioned, so a changed shape gets a new type.</summary>
    public const string MessageType = "defra.livestock.cattle.move-bundle.v1";

    /// <summary>Gets or sets the submission ID the API gave the bundle (the submission's public reference). It is the idempotency key.</summary>
    public Guid SubmissionId { get; set; }

    /// <summary>Gets or sets the correlation ID of the request that submitted the bundle.</summary>
    public string? CorrelationId { get; set; }

    /// <summary>Gets or sets when the API accepted the bundle.</summary>
    public DateTimeOffset AcceptedAt { get; set; }

    /// <summary>Gets or sets the bundle exactly as the caller sent it.</summary>
    public MoveBundleRequest Bundle { get; set; } = null!;
}
