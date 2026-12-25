using System.Globalization;
using Pena_e_Arte.Application.SupportAssistant;

namespace Pena_e_Arte.SupportEval;

/// <summary>
/// Adds up what every answer cost, in one file that all runs share, and refuses the next call at the limit. The amount
/// for a call is only known afterwards, so a run can end a few cents above it, never more.
/// </summary>
internal sealed class Spending(string file, decimal limitUsd)
{
    private readonly Lock _lock = new();

    public decimal Total
    {
        get
        {
            lock (_lock)
                return File.Exists(file)
                    ? File.ReadLines(file).Where(l => l.Contains('\t')).Sum(l => decimal.Parse(l.Split('\t')[^1], NumberStyles.Float, CultureInfo.InvariantCulture))
                    : 0;
        }
    }

    public void MustHaveRoom()
    {
        if (Total >= limitUsd) throw new InvalidOperationException($"The limit of ${limitUsd} is reached. Nothing more is asked.");
    }

    public void Add(string what, string model, int input, int output, decimal usd)
    {
        lock (_lock) File.AppendAllText(file, string.Create(CultureInfo.InvariantCulture, $"{what}\t{model}\t{input}\t{output}\t{usd}\n"));
    }
}

/// <summary>The real client, with the bill kept and the last raw answer at hand for whoever has to find out why.</summary>
internal sealed class CountedModel(ISupportModelClient real, ISupportSettings settings, Spending spending, string what) : ISupportModelClient
{
    public bool TakesPictures => real.TakesPictures;
    public string? LastRaw { get; private set; }
    public decimal LastCost { get; private set; }

    public async Task<SupportModelReply> AskAsync(string system, string user, SupportPicture? picture = null)
    {
        spending.MustHaveRoom();
        SupportModelReply reply = await real.AskAsync(system, user, picture);
        LastRaw = reply.Text;
        LastCost = settings.CostOf(reply.Tokens);
        spending.Add(what, settings.Model, reply.Tokens.Input + reply.Tokens.CacheRead + reply.Tokens.CacheWrite, reply.Tokens.Output, LastCost);
        return reply;
    }
}
