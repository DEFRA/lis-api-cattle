// <copyright file="LuisImportSummary.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Integrations.Luis;

/// <summary>What importing one message did.</summary>
/// <param name="TagsAdded">The tag numbers added.</param>
/// <param name="PiecesAdded">The physical tags (ears) added.</param>
/// <param name="Cancelled">The tag numbers cancelled.</param>
/// <param name="Replicas">The replicas recorded.</param>
/// <param name="Unchanged">The records that changed nothing, because LIS already had what they said.</param>
/// <param name="Rejected">The records that could not be applied.</param>
public sealed record LuisImportSummary(int TagsAdded, int PiecesAdded, int Cancelled, int Replicas, int Unchanged, int Rejected);
