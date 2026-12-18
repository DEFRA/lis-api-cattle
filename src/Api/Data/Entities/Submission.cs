// <copyright file="Submission.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Api.Data.Entities;

public class Submission
{
    private readonly List<SubmissionAnimal> animals = [];

    public Submission(string clientReference, string countyParishHolding, string submittedBy, string status = Statuses.Submitted, string type = SubmissionTypes.Registration)
        : this(Guid.NewGuid(), clientReference, countyParishHolding, submittedBy, status, type)
    {
    }

    public Submission(Guid reference, string clientReference, string countyParishHolding, string submittedBy, string status = Statuses.Submitted, string type = SubmissionTypes.Registration)
    {
        if (reference == Guid.Empty)
        {
            throw new ArgumentException("Submission reference must be valid.", nameof(reference));
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(clientReference);
        ArgumentException.ThrowIfNullOrWhiteSpace(countyParishHolding);
        ArgumentException.ThrowIfNullOrWhiteSpace(submittedBy);
        ArgumentException.ThrowIfNullOrWhiteSpace(status);
        ArgumentException.ThrowIfNullOrWhiteSpace(type);

        Reference = reference;
        Type = type;
        ClientReference = clientReference;
        CountyParishHolding = countyParishHolding;
        SubmittedBy = submittedBy;
        Status = status;
        CreatedAt = DateTimeOffset.UtcNow;
    }

    /// <summary>Gets the internal ID, assigned by the database when the submission is first saved.</summary>
    public long Id { get; }

    /// <summary>
    /// Gets the public reference: created by the API when it accepts the bundle, returned to the caller and carried on
    /// every message and event about the bundle (it is also the CTS transaction ID and the CADS idempotency key).
    /// </summary>
    public Guid Reference { get; private set; }

    public string ClientReference { get; private set; }

    public string CountyParishHolding { get; private set; }

    public string SubmittedBy { get; private set; }

    public string Status { get; private set; }

    /// <summary>Gets the kind of bundle (see <see cref="SubmissionTypes"/>).</summary>
    public string Type { get; private set; } = SubmissionTypes.Registration;

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset? UpdatedAt { get; }

    public string? CorrelationId { get; private set; }

    public string? ErrorCode { get; }

    public string? ErrorText { get; }

    public DateTimeOffset? CompletedAt { get; }

    public IReadOnlyCollection<SubmissionAnimal> Animals => animals.AsReadOnly();

    // Sonar S107: one parameter per animal column, matching the SubmissionAnimal constructor it calls.
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Major Code Smell", "S107:Methods should not have too many parameters", Justification = "One parameter per animal column, as the SubmissionAnimal constructor takes.")]
    public SubmissionAnimal AddAnimal(
        string earTag,
        string status = Statuses.Submitted,
        DateOnly? dateBirth = null,
        string? sex = null,
        string? breed = null,
        string? damType = null,
        string? damGeneticEarTag = null,
        string? damSurrogateEarTag = null,
        string? sireEarTag = null,
        string? sireName = null)
    {
        var animal = new SubmissionAnimal(
            this,
            earTag,
            status,
            dateBirth,
            sex,
            breed,
            damType,
            damGeneticEarTag,
            damSurrogateEarTag,
            sireEarTag,
            sireName);

        animals.Add(animal);
        return animal;
    }

    public void UpdateStatus(string newStatus)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(newStatus);
        Status = newStatus;
    }

    public void MarkAsProcessing()
    {
        Status = Statuses.Processing;
    }

    public void MarkAsComplete()
    {
        Status = Statuses.Complete;
    }

    public void MarkAsError()
    {
        Status = Statuses.Error;
    }

    public void RecordCorrelationId(string? correlationId)
    {
        CorrelationId = string.IsNullOrWhiteSpace(correlationId) ? null : correlationId;
    }

    public void RefreshStatusFromAnimals()
    {
        if (animals.Count == 0)
        {
            return;
        }

        if (animals.Any(a => a.Status == Statuses.Error))
        {
            Status = Statuses.Error;
        }
        else if (animals.Any(a => a.Status == Statuses.Processing || a.Status == Statuses.Submitted || a.Status == Statuses.Pending))
        {
            Status = Statuses.Processing;
        }
        else if (animals.All(a => a.Status == Statuses.Complete))
        {
            Status = Statuses.Complete;
        }
    }
}
