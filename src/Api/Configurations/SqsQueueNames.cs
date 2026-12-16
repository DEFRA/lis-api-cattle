// <copyright file="SqsQueueNames.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Api.Configurations;

/// <summary>
/// The keys under <c>AWS:Queues</c>. In CDP app-config each is set as, for example, <c>AWS__Queues__Move__QueueUrl</c>.
/// </summary>
public static class SqsQueueNames
{
    // LREG-925: bundles queued by POST /v1/registrations.
    public const string Registration = "Registration";

    // LREG-1061: bundles queued by POST /v1/moves.
    public const string Move = "Move";
}
