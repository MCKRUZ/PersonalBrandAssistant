namespace PBA.Application.Features.FormatPredictor.Results.Statistics;

/// <summary>
/// The grid the hierarchical beta-binomial is integrated over (slice 5 plan 4.3). Each format's rate is
/// Beta(mu M, (1 - mu) M): mu is the typical rate and M how strongly formats are pulled toward it.
/// <para>
/// logit mu has 60 points centred on B0, spanning 6 of B0's standard deviations either way (at least 0.3).
/// When the two outermost rows at either end hold 0.1% of the weight or more, the span doubles, up to 8 times.
/// log M has 60 points from 0 to log 100,000. The starting belief is mu (1 - mu) M^(-3/2) on this scale, our
/// measured choice rather than the textbook M^(-1/2); M = 1, the lower edge, is part of the model.
/// </para>
/// Log-likelihoods come from precomputed running sums of log(a + i), so a bootstrap replicate costs only
/// table lookups. Replicates reuse this grid and its tables, built once from the observed data.
/// </summary>
public sealed class BetaBinomialGrid
{
    public const int MuPoints = 60;
    public const int MPoints = 60;
    public const double PriorExponentOnM = -1.5;
    public const double EdgeWeightLimit = 1e-3;
    public static readonly double MaxLogM = Math.Log(100_000);
    private static readonly double[] Widenings = [1, 2, 4, 8];

    private readonly double[] _a;
    private readonly double[] _b;
    private readonly double[] _logPrior;
    private readonly double[][] _riseA;
    private readonly double[][] _riseB;
    private readonly double[][] _riseM;
    private readonly double[] _weights;

    private BetaBinomialGrid(IReadOnlyList<FormatCount> counts, double widening)
    {
        Widening = widening;
        var maxChannels = counts.Max(c => c.Channels);
        (_a, _b, _logPrior) = Points(counts, widening);
        _riseA = [.. _a.Select(a => Rising(a, maxChannels))];
        _riseB = [.. _b.Select(b => Rising(b, maxChannels))];
        _riseM = [.. Enumerable.Range(0, MPoints).Select(m => Rising(Math.Exp(LogM(m)), maxChannels))];
        _weights = Normalise(counts);
        EdgeWeight = EdgeShare(_weights);
    }

    public static int PointCount => MuPoints * MPoints;

    /// <summary>How many times the starting span the final mu range covers: 1, 2, 4 or 8.</summary>
    public double Widening { get; }

    /// <summary>Weight held by the two outermost mu rows at each end, after any widening.</summary>
    public double EdgeWeight { get; }

    /// <summary>Posterior weight of each grid point for the observed data, summing to 1.</summary>
    public IReadOnlyList<double> Weights => _weights;

    public double A(int point) => _a[point];

    public double B(int point) => _b[point];

    /// <summary>Builds the grid for these counts, widening the mu range until its edges hold almost nothing.</summary>
    public static BetaBinomialGrid Fit(IReadOnlyList<FormatCount> counts)
    {
        if (counts.Count == 0 || counts.Any(c => c.Channels <= 0 || c.Successes < 0 || c.Successes > c.Channels))
        {
            throw new ArgumentException("Every format needs at least one channel and a valid success count.", nameof(counts));
        }

        BetaBinomialGrid grid = null!;
        foreach (var widening in Widenings)
        {
            grid = new BetaBinomialGrid(counts, widening);
            if (grid.EdgeWeight < EdgeWeightLimit)
            {
                break;
            }
        }

        return grid;
    }

    /// <summary>Log of the beta-binomial likelihood of every format's counts, at one grid point.</summary>
    public double LogLikelihood(int point, IReadOnlyList<FormatCount> counts)
    {
        var row = _riseM[point % MPoints];
        var sum = 0.0;
        foreach (var c in counts)
        {
            sum += _riseA[point][c.Successes] + _riseB[point][c.Failures] - row[c.Channels];
        }

        return sum;
    }

    /// <summary>A format's posterior mean, exactly, from the weights: no draws. The agreement check uses it.</summary>
    public double PosteriorMean(FormatCount count)
    {
        var mean = 0.0;
        for (var point = 0; point < PointCount; point++)
        {
            mean += _weights[point] * (_a[point] + count.Successes) / (_a[point] + _b[point] + count.Channels);
        }

        return mean;
    }

    /// <summary>
    /// Twice the log-likelihood gap between the best grid point and the best point with log M at its upper
    /// bound, where every format effectively shares one rate. Large means formats differ.
    /// </summary>
    public double LikelihoodRatio(IReadOnlyList<FormatCount> counts)
    {
        var best = double.NegativeInfinity;
        var bestShared = double.NegativeInfinity;
        for (var point = 0; point < PointCount; point++)
        {
            var ll = LogLikelihood(point, counts);
            best = Math.Max(best, ll);
            if (point % MPoints == MPoints - 1)
            {
                bestShared = Math.Max(bestShared, ll);
            }
        }

        return 2 * (best - bestShared);
    }

    private static double LogM(int m) => MaxLogM * m / (MPoints - 1);

    private static (double[] A, double[] B, double[] LogPrior) Points(IReadOnlyList<FormatCount> counts, double widening)
    {
        double successes = counts.Sum(c => c.Successes);
        double channels = counts.Sum(c => c.Channels);
        var m0 = (successes + 0.5) / (channels + 1);
        var sd = Math.Sqrt(m0 * (1 - m0) / (channels + 2)) / (m0 * (1 - m0));
        var half = 6 * Math.Max(sd, 0.05) * widening;
        var centre = Math.Log(m0 / (1 - m0));
        var (a, b, prior) = (new double[PointCount], new double[PointCount], new double[PointCount]);
        for (var i = 0; i < MuPoints; i++)
        {
            var mu = 1 / (1 + Math.Exp(-(centre - half + (2 * half * i / (MuPoints - 1)))));
            for (var m = 0; m < MPoints; m++)
            {
                var point = (i * MPoints) + m;
                var size = Math.Exp(LogM(m));
                (a[point], b[point]) = (mu * size, (1 - mu) * size);
                prior[point] = Math.Log(mu) + Math.Log(1 - mu) + (PriorExponentOnM * LogM(m));
            }
        }

        return (a, b, prior);
    }

    // rise[i] = log a + log(a + 1) + ... + log(a + i - 1), so log Gamma(a + i) - log Gamma(a) = rise[i].
    private static double[] Rising(double start, int length)
    {
        var rise = new double[length + 1];
        for (var i = 1; i <= length; i++)
        {
            rise[i] = rise[i - 1] + Math.Log(start + i - 1);
        }

        return rise;
    }

    private double[] Normalise(IReadOnlyList<FormatCount> counts)
    {
        var log = new double[PointCount];
        for (var point = 0; point < PointCount; point++)
        {
            log[point] = LogLikelihood(point, counts) + _logPrior[point];
        }

        var max = log.Max();
        var weights = log.Select(l => Math.Exp(l - max)).ToArray();
        var total = weights.Sum();
        return [.. weights.Select(w => w / total)];
    }

    private static double EdgeShare(double[] weights)
    {
        var edge = 0.0;
        foreach (var row in new[] { 0, 1, MuPoints - 2, MuPoints - 1 })
        {
            for (var m = 0; m < MPoints; m++)
            {
                edge += weights[(row * MPoints) + m];
            }
        }

        return edge;
    }
}
