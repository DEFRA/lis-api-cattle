// <copyright file="OpenApiMetadata.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Api.Endpoints.EarTag;

/// <summary>Contains OpenAPI metadata for ear tag endpoints.</summary>
public static class OpenApiMetadata
{
    /// <summary>The OpenAPI tag applied to ear tag endpoints.</summary>
    public const string Tag = nameof(RouteNames.EarTags);

    /// <summary>Contains metadata for the get-ear-tags-for-holding endpoint.</summary>
    public static class GetEarTagsForHoldingRoute
    {
        /// <summary>Gets the endpoint route name.</summary>
        public const string Name = "GetEarTagsForHolding";

        /// <summary>Gets the endpoint summary.</summary>
        public const string Summary = "Get the ear tags issued to a holding.";

        /// <summary>Gets the endpoint description.</summary>
        public const string Description =
            "Lists the number and status of each ear tag issued to the given county, parish and holding, ordered by " +
            "tag. Pass a status (NEW, CANCELLED, USED or DEAD) for the tags in that status; NEW tags are the ones " +
            "that can be allocated to an animal. Without a status every tag is returned. Any other status is " +
            "rejected with 400.";
    }

    /// <summary>Contains metadata for the get-ear-tag endpoint.</summary>
    public static class GetEarTagRoute
    {
        /// <summary>Gets the endpoint route name.</summary>
        public const string Name = "GetEarTag";

        /// <summary>Gets the endpoint summary.</summary>
        public const string Summary = "Get an ear tag.";

        /// <summary>Gets the endpoint description.</summary>
        public const string Description =
            "Returns the ear tag and its current status. Spaces in the tag are ignored and it is not case-sensitive.";
    }

    /// <summary>Contains metadata for the mark-ear-tag-used endpoint.</summary>
    public static class MarkEarTagUsedRoute
    {
        /// <summary>Gets the endpoint route name.</summary>
        public const string Name = "MarkEarTagUsed";

        /// <summary>Gets the endpoint summary.</summary>
        public const string Summary = "Mark an ear tag as used.";

        /// <summary>Gets the endpoint description.</summary>
        public const string Description =
            "Allocates a NEW ear tag to an animal (NEW to USED). Returns 409 when the tag is not NEW.";
    }

    /// <summary>Contains metadata for the cancel-ear-tag endpoint.</summary>
    public static class CancelEarTagRoute
    {
        /// <summary>Gets the endpoint route name.</summary>
        public const string Name = "CancelEarTag";

        /// <summary>Gets the endpoint summary.</summary>
        public const string Summary = "Cancel an ear tag.";

        /// <summary>Gets the endpoint description.</summary>
        public const string Description =
            "Cancels a NEW ear tag (NEW to CANCELLED); a reason is required. The tag is kept and can be reinstated " +
            "if it was cancelled by mistake. Returns 409 when the tag is not NEW.";
    }

    /// <summary>Contains metadata for the reinstate-ear-tag endpoint.</summary>
    public static class ReinstateEarTagRoute
    {
        /// <summary>Gets the endpoint route name.</summary>
        public const string Name = "ReinstateEarTag";

        /// <summary>Gets the endpoint summary.</summary>
        public const string Summary = "Reinstate a cancelled ear tag.";

        /// <summary>Gets the endpoint description.</summary>
        public const string Description =
            "Un-cancels an ear tag that was cancelled by mistake, making it available again (CANCELLED to NEW). " +
            "Returns 409 when the tag is not CANCELLED.";
    }

    /// <summary>Contains metadata for the record-ear-tag-death endpoint.</summary>
    public static class RecordEarTagDeathRoute
    {
        /// <summary>Gets the endpoint route name.</summary>
        public const string Name = "RecordEarTagDeath";

        /// <summary>Gets the endpoint summary.</summary>
        public const string Summary = "Record that an ear tag's animal has died.";

        /// <summary>Gets the endpoint description.</summary>
        public const string Description =
            "Records that the animal wearing a used ear tag has died (USED to DEAD). Returns 409 when the tag is not USED.";
    }

    /// <summary>Contains metadata for the resurrect-ear-tag endpoint.</summary>
    public static class ResurrectEarTagRoute
    {
        /// <summary>Gets the endpoint route name.</summary>
        public const string Name = "ResurrectEarTag";

        /// <summary>Gets the endpoint summary.</summary>
        public const string Summary = "Put a dead ear tag back in use.";

        /// <summary>Gets the endpoint description.</summary>
        public const string Description =
            "Puts a dead ear tag back in use because its animal, believed dead, has been found alive (DEAD to USED). " +
            "Returns 409 when the tag is not DEAD.";
    }
}
