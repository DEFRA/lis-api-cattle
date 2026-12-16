// <copyright file="CtsValidationResultsState.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Integrations.Cts;

/// <summary>The state of a <c>Get_Register_*_Validation_Results</c> call.</summary>
public enum CtsValidationResultsState
{
    /// <summary>CTS returned results for some or all of the rows.</summary>
    Ready,

    /// <summary>CTS has not finished validating the request yet (<c>CTWS806</c>).</summary>
    NotReady,

    /// <summary>The call failed. See <see cref="CtsValidationResults.ErrorCode"/>.</summary>
    Failed,
}
