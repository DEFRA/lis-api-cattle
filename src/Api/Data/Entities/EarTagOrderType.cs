// <copyright file="EarTagOrderType.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Api.Data.Entities;

/// <summary>
/// How an ear tag was ordered. The values are the ids of the <c>eartag.order_type</c> lookup rows.
/// </summary>
public enum EarTagOrderType : short
{
    /// <summary>Ordered as a conventional tag.</summary>
    Conventional = 1,

    /// <summary>An electronic identification (EID) tag.</summary>
    Eid = 2,

    /// <summary>A tag ordered to reinstate a cancelled one.</summary>
    Reinstatement = 3,

    /// <summary>A replica reissued for a lost or damaged tag.</summary>
    Replica = 4,

    /// <summary>Ordered as a slaughter tag.</summary>
    Slaughter = 5,
}
