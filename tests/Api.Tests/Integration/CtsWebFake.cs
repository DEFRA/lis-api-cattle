// <copyright file="CtsWebFake.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Api.Tests.Integration;

using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Xml.Linq;
using Defra.Livestock.Api.Configurations;
using Defra.Livestock.Integrations.Cts;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

/// <summary>
/// Replays lis-fake-service's cts_ws behaviour that matters to LIS: the TransferDataHex and CTS Online credentials
/// are checked, a TxnId is accepted once (a resend gets CTWS807), and a receipt is returned. Asked for a receipt's
/// results, it answers CTWS002 for an unknown receipt and CTWS806 on the first call, then returns
/// <see cref="RowsReleasedPerPoll"/> more rows on each call, rejecting <see cref="RejectedEarTags"/> with CTWS014.
/// Births and movements (moves and deaths) are both understood, each answered in its own results shape.
/// </summary>
internal sealed class CtsWebFake : HttpMessageHandler
{
    public const string DthUser = "integration-dth";
    public const string CtsOnlineUser = "int-cts";
    public static readonly string DthSecretValue = TestSecrets.Create();
    public static readonly string CtsOnlineSecretValue = TestSecrets.Create(TestSecrets.CtsOnlinePasswordMaxLength);

    // Receipts are unique across fakes, as real CTS receipts are, because requests from earlier tests stay in the
    // database.
    private static readonly System.Runtime.CompilerServices.StrongBox<long> NextReceipt = new(1000);

    private static readonly XNamespace BirthsNamespace = "http://defra.bcms.ctws/register_births_request";

    private readonly ConcurrentDictionary<long, (bool Births, string TxnId, List<(int RowNum, string EarTag)> Rows)> submissions = new();

    public ConcurrentDictionary<long, int> ResultPolls { get; } = new();

    public int RowsReleasedPerPoll { get; init; } = int.MaxValue;

    public HashSet<string> RejectedEarTags { get; } = new(StringComparer.Ordinal);

    /// <summary>Gets the number of times each TxnId was sent.</summary>
    public ConcurrentDictionary<string, int> Sends { get; } = new();

    /// <summary>Gets each request's data payload, as CTS received it.</summary>
    public ConcurrentBag<string> Payloads { get; } = [];

    public ConcurrentBag<string> CorrelationIds { get; } = [];

    public TimeSpan Delay { get; init; } = TimeSpan.Zero;

    /// <summary>Gets or sets the rejection every send gets, if any.</summary>
    public (string ExNum, string ExMsg)? Reject { get; set; }

    /// <summary>Gets or sets a value indicating whether CTS cannot be reached.</summary>
    public bool Unavailable { get; set; }

    /// <summary>A client for this fake, with no retry delay.</summary>
    /// <returns>The client.</returns>
    public CtsWebClient CreateClient() => new(
        new HttpClient(this),
        Options.Create(new CtsWebOptions
        {
            Url = "http://cts.test/cts_ws/DefraDataTransferPublicNWSE.asmx",
            ServiceName = "DEFRA-CTWS-FULL-PROVING",
            DthUsername = DthUser,
            DthPassword = DthSecretValue,
            CtsOnlineUsername = CtsOnlineUser,
            CtsOnlinePassword = CtsOnlineSecretValue,
            RetryDelayMilliseconds = 0,
            MaxAttempts = 1,
        }),
        NullLogger<CtsWebClient>.Instance);

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        if (Unavailable)
        {
            return new HttpResponseMessage(HttpStatusCode.ServiceUnavailable) { Content = new StringContent("<busy/>") };
        }

        if (request.Headers.TryGetValues(TraceHeaders.CdpRequestId, out var correlation))
        {
            CorrelationIds.Add(correlation.Single());
        }

        var envelope = XElement.Parse(await request.Content!.ReadAsStringAsync(cancellationToken));
        var transfer = envelope.Descendants(CtsWebClient.DefraNamespace + "TransferDataHex").Single();
        if (transfer.Element(CtsWebClient.DefraNamespace + "username")?.Value != DthUser
            || transfer.Element(CtsWebClient.DefraNamespace + "password")?.Value != Md5(DthSecretValue))
        {
            return new HttpResponseMessage(HttpStatusCode.InternalServerError) { Content = new StringContent("<soap:Envelope xmlns:soap=\"http://schemas.xmlsoap.org/soap/envelope/\"><soap:Body><soap:Fault><faultcode>soap:Client</faultcode><faultstring>Authentication failed</faultstring></soap:Fault></soap:Body></soap:Envelope>") };
        }

        var payload = Encoding.UTF8.GetString(Convert.FromBase64String(transfer.Element(CtsWebClient.DefraNamespace + "data")!.Value));
        var data = XElement.Parse(payload);
        var user = data.Element(data.Name.Namespace + "Authentication")?.Element("CTS_OL_User");
        if (user?.Attribute("Usr")?.Value != CtsOnlineUser || user.Attribute("Pwd")?.Value != CtsOnlineSecretValue)
        {
            return Result("<SystemException ExNum=\"CTWS001\" ExMsg=\"Authentication failed\"/>");
        }

        await Task.Delay(Delay, cancellationToken);

        var type = transfer.Element(CtsWebClient.DefraNamespace + "type")?.Value;
        if (type is CtsGetResultsRequestBuilder.BirthResultsOperation or CtsGetResultsRequestBuilder.MovementResultsOperation)
        {
            return Results(long.Parse(data.Element(CtsGetResultsRequestBuilder.Namespace + "Receipt")!.Attribute("Num")!.Value, CultureInfo.InvariantCulture));
        }

        Payloads.Add(payload);
        if (Reject is { } reject)
        {
            return Result($"<SystemException ExNum=\"{reject.ExNum}\" ExMsg=\"{reject.ExMsg}\"/>");
        }

        var txnId = data.Descendants().First(e => e.Attribute("TxnId") != null).Attribute("TxnId")!.Value;
        if (Sends.AddOrUpdate(txnId, 1, (_, count) => count + 1) > 1)
        {
            return Result("<SystemException ExNum=\"CTWS807\" ExMsg=\"Request rejected - already submitted\"/>");
        }

        var receipt = Interlocked.Increment(ref NextReceipt.Value);
        var rows = data.Descendants()
            .Where(e => e.Name.LocalName is "Birth" or "Mov" && e.Attribute("RowNum") != null)
            .Select(e => (int.Parse(e.Attribute("RowNum")!.Value, CultureInfo.InvariantCulture), e.Attribute("Etg")!.Value))
            .ToList();
        submissions[receipt] = (data.Name.Namespace == BirthsNamespace, txnId, rows);
        return Result($"<MsgReceipt xmlns=\"http://defra.bcms.ctws/asynchronous_receipt\"><Receipt Num=\"{receipt}\"/></MsgReceipt>");
    }

    private static HttpResponseMessage Result(string inner)
    {
        var data = Convert.ToBase64String(Encoding.UTF8.GetBytes("<?xml version=\"1.0\" encoding=\"utf-8\"?>" + inner));
        return new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(
                $"<?xml version=\"1.0\" encoding=\"utf-8\"?><soap:Envelope xmlns:soap=\"http://schemas.xmlsoap.org/soap/envelope/\"><soap:Body><TransferDataHexResponse xmlns=\"http://www.defra.gov.uk\"><TransferDataHexResult>{data}</TransferDataHexResult></TransferDataHexResponse></soap:Body></soap:Envelope>",
                Encoding.UTF8,
                "text/xml"),
        };
    }

#pragma warning disable CA5351, S4790
    private static string Md5(string value) => Convert.ToHexStringLower(MD5.HashData(Encoding.ASCII.GetBytes(value)));
#pragma warning restore CA5351, S4790

    private HttpResponseMessage Results(long receipt)
    {
        if (!submissions.TryGetValue(receipt, out var submission))
        {
            return Result($"<SystemException ExNum=\"CTWS002\" ExMsg=\"Receipt '{receipt}' not found\"/>");
        }

        var poll = ResultPolls.AddOrUpdate(receipt, 1, (_, count) => count + 1);
        if (poll == 1)
        {
            return Result("<SystemException ExNum=\"CTWS806\" ExMsg=\"Results not yet available\"/>");
        }

        var (root, ns, row) = submission.Births
            ? ("BirthResults", "http://defra.bcms.ctws/register_births_request_results", "Birth")
            : ("MovResults", "http://defra.bcms.ctws/register_movements_request_results", "Mov");
        var released = submission.Rows.Take((int)Math.Min(int.MaxValue, (long)RowsReleasedPerPoll * (poll - 1))).ToList();
        var accepted = string.Concat(released.Where(r => !RejectedEarTags.Contains(r.EarTag)).Select(r => $"<Accept RowNum=\"{r.RowNum}\"/>"));
        var rejected = string.Concat(released.Where(r => RejectedEarTags.Contains(r.EarTag)).Select(r =>
            $"<Reject><{row} RowNum=\"{r.RowNum}\" Etg=\"{r.EarTag}\"/><Causes><Cause Code=\"CTWS014\" Desc=\"Invalid Breed\" Sev=\"e\" Field=\"Brd\"/></Causes></Reject>"));
        return Result(
            $"<{root} xmlns=\"{ns}\"><Results TxnId=\"{submission.TxnId}\">"
            + (accepted.Length > 0 ? $"<Accepted>{accepted}</Accepted>" : string.Empty)
            + (rejected.Length > 0 ? $"<Rejected>{rejected}</Rejected>" : string.Empty)
            + $"</Results></{root}>");
    }
}
