// <copyright file="CtsRequest.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Integrations.Cts.Data;

using System.Globalization;
using System.Xml.Linq;

/// <summary>
/// One request to CTS (<c>cts.requests</c>): the births, moves or deaths LIS recorded for one submission, and where
/// CTS has got to with them.
/// </summary>
public sealed class CtsRequest
{
    /// <summary>
    /// Initializes a new instance of the <see cref="CtsRequest"/> class for a request that has not been sent.
    /// </summary>
    /// <param name="submissionId">The LIS submission the request reports.</param>
    /// <param name="kind">What it reports (see <see cref="CtsRequestKinds"/>).</param>
    /// <param name="txnId">The CTS transaction ID.</param>
    /// <param name="payload">The request XML, without the CTS Online credentials.</param>
    /// <param name="createdAt">When it was stored.</param>
    public CtsRequest(Guid submissionId, string kind, string txnId, string payload, DateTimeOffset createdAt)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(txnId);
        ArgumentException.ThrowIfNullOrWhiteSpace(payload);

        Id = Guid.NewGuid();
        SubmissionId = submissionId;
        Kind = kind;
        Operation = CtsRequestKinds.RegisterOperation(kind);
        TxnId = txnId;
        Payload = payload;
        Status = CtsRequestStatuses.Pending;
        CreatedAt = createdAt;
        UpdatedAt = createdAt;
    }

    private CtsRequest()
    {
    }

    public Guid Id { get; private set; }

    public Guid SubmissionId { get; private set; }

    public string Kind { get; private set; } = string.Empty;

    public string TxnId { get; private set; } = string.Empty;

    public string Operation { get; private set; } = string.Empty;

    public string Payload { get; private set; } = string.Empty;

    public string Status { get; private set; } = CtsRequestStatuses.Pending;

    public long? ReceiptNumber { get; private set; }

    public DateTimeOffset? SentAt { get; private set; }

    public DateTimeOffset? LastPolledAt { get; private set; }

    public int PollCount { get; private set; }

    public DateTimeOffset? CompletedAt { get; private set; }

    public string? ErrorCode { get; private set; }

    public string? ErrorText { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset UpdatedAt { get; private set; }

    /// <summary>Records the receipt CTS returned.</summary>
    /// <param name="receiptNumber">The receipt.</param>
    /// <param name="at">When CTS returned it.</param>
    public void MarkSent(long receiptNumber, DateTimeOffset at)
    {
        EnsureStatus(CtsRequestStatuses.Pending);
        Status = CtsRequestStatuses.Sent;
        ReceiptNumber = receiptNumber;
        SentAt = at;
        UpdatedAt = at;
    }

    /// <summary>Records that CTS rejected the request, or that its results can never be fetched.</summary>
    /// <param name="errorCode">The CTS error code.</param>
    /// <param name="errorText">The CTS error text.</param>
    /// <param name="at">When it failed.</param>
    public void MarkFailed(string errorCode, string errorText, DateTimeOffset at)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(errorCode);
        ArgumentException.ThrowIfNullOrWhiteSpace(errorText);

        Status = CtsRequestStatuses.Failed;
        ErrorCode = errorCode;
        ErrorText = errorText;
        UpdatedAt = at;
    }

    /// <summary>Records that CTS was asked for the request's results.</summary>
    /// <param name="at">When CTS was asked.</param>
    public void RecordPoll(DateTimeOffset at)
    {
        LastPolledAt = at;
        PollCount++;
        UpdatedAt = at;
    }

    /// <summary>Records that CTS returned a result for every row.</summary>
    /// <param name="at">When the last results were returned.</param>
    public void MarkComplete(DateTimeOffset at)
    {
        EnsureStatus(CtsRequestStatuses.Sent);
        Status = CtsRequestStatuses.Complete;
        CompletedAt = at;
        UpdatedAt = at;
    }

    /// <summary>
    /// The ear tag sent in each row, by row number, read from the stored request, so CTS's results can be matched to
    /// the animals that were sent.
    /// </summary>
    /// <returns>The ear tags by row number.</returns>
    public IReadOnlyDictionary<int, string> Rows()
    {
        var (ns, rowName) = Kind == CtsRequestKinds.Births
            ? (CtsBirthRequestBuilder.Namespace, "Birth")
            : (CtsMovementRequestBuilder.Namespace, "Mov");

        var rows = new Dictionary<int, string>();
        foreach (var row in XElement.Parse(Payload).Descendants(ns + rowName))
        {
            if (int.TryParse(row.Attribute("RowNum")?.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var rowNum)
                && row.Attribute("Etg")?.Value is { Length: > 0 } earTag)
            {
                rows[rowNum] = earTag;
            }
        }

        return rows;
    }

    private void EnsureStatus(string expected)
    {
        if (Status != expected)
        {
            throw new InvalidOperationException($"CTS request {Id} is {Status}, not {expected}.");
        }
    }
}
