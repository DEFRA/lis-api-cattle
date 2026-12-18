// <copyright file="StoredEntities.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Api.Tests;

using System.Reflection;
using Defra.Livestock.Api.Data.Entities;

/// <summary>
/// Entities as they are once saved. The database assigns every ID, so a unit test that needs one (to tell two
/// submissions apart, say) sets it here the way EF Core does: through the property's backing field.
/// </summary>
internal static class StoredEntities
{
    private const string FarmUser = "registrar";

    public static T WithId<T>(this T entity, long id)
        where T : class
    {
        var field = typeof(T).GetField("<Id>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic)
            ?? throw new InvalidOperationException($"{typeof(T).Name} has no auto-property Id.");
        field.SetValue(entity, id);
        return entity;
    }

    public static Submission Submission(long id, string cph = "10/081/1234", string type = SubmissionTypes.Move) =>
        new Submission($"REF-{id}", cph, FarmUser, type: type).WithId(id);

    public static Animal Animal(long id, string earTag = "UK123456100001")
    {
        var submission = Submission(id, type: SubmissionTypes.Registration);
        return new Animal(submission.AddAnimal(earTag), earTag).WithId(id);
    }
}
