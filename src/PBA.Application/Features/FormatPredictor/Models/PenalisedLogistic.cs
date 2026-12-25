using MathNet.Numerics.LinearAlgebra;

namespace PBA.Application.Features.FormatPredictor.Models;

/// <summary>
/// Logistic regression with an L2 penalty on every weight but the intercept, fitted by iteratively reweighted least
/// squares (slice 7 plan 3.3). The penalty pulls a small format toward the overall rate. The penalty is picked from
/// <see cref="Penalties"/> by 5-fold cross-validation in enrolment order, so the same rows always give the same model.
/// </summary>
public static class PenalisedLogistic
{
    public static IReadOnlyList<double> Penalties { get; } = [1.0, 4.0, 16.0, 64.0];
    public const int Folds = 5;
    private const int MaxIterations = 50;
    private const double Tolerance = 1e-7;

    /// <summary>Fits one model. Rows are feature vectors without the intercept; outcomes are 0 or 1.</summary>
    public static LogisticFit Fit(IReadOnlyList<double[]> rows, IReadOnlyList<double> outcomes, double penalty)
    {
        ArgumentOutOfRangeException.ThrowIfZero(rows.Count);
        var x = Design(rows);
        var y = Vector<double>.Build.Dense([.. outcomes]);
        var p = x.ColumnCount;
        var penaltyDiagonal = Vector<double>.Build.Dense(p, i => i == 0 ? 0.0 : penalty);
        var w = Vector<double>.Build.Dense(p);
        for (var iteration = 0; iteration < MaxIterations; iteration++)
        {
            var probability = (x * w).Map(Sigmoid);
            var gradient = x.TransposeThisAndMultiply(probability - y) + penaltyDiagonal.PointwiseMultiply(w);
            var weights = probability.Map(q => q * (1 - q));
            var hessian = x.TransposeThisAndMultiply(x.MapIndexed((r, _, v) => v * weights[r]));
            for (var i = 0; i < p; i++)
            {
                hessian[i, i] += penaltyDiagonal[i] + 1e-9;
            }
            var step = hessian.Cholesky().Solve(gradient);
            w -= step;
            if (step.AbsoluteMaximum() < Tolerance)
            {
                break;
            }
        }
        return new LogisticFit(w[0], [.. w.SubVector(1, p - 1)], penalty);
    }

    /// <summary>The penalty with the lowest held-out squared error over contiguous folds; ties keep the smaller one.</summary>
    public static double ChoosePenalty(IReadOnlyList<double[]> rows, IReadOnlyList<double> outcomes)
    {
        var best = Penalties[0];
        var bestLoss = double.PositiveInfinity;
        foreach (var penalty in Penalties)
        {
            var loss = CrossValidatedLoss(rows, outcomes, penalty);
            if (loss < bestLoss)
            {
                (best, bestLoss) = (penalty, loss);
            }
        }
        return best;
    }

    /// <summary>Chooses the penalty, then fits on every row.</summary>
    public static LogisticFit FitWithChosenPenalty(IReadOnlyList<double[]> rows, IReadOnlyList<double> outcomes) =>
        Fit(rows, outcomes, ChoosePenalty(rows, outcomes));

    public static double Sigmoid(double z) => z >= 0 ? 1 / (1 + Math.Exp(-z)) : Math.Exp(z) / (1 + Math.Exp(z));

    private static double CrossValidatedLoss(IReadOnlyList<double[]> rows, IReadOnlyList<double> outcomes, double penalty)
    {
        var n = rows.Count;
        var loss = 0.0;
        for (var fold = 0; fold < Folds; fold++)
        {
            var train = Enumerable.Range(0, n).Where(i => i * Folds / n != fold).ToList();
            var held = Enumerable.Range(0, n).Where(i => i * Folds / n == fold).ToList();
            if (train.Count == 0 || held.Count == 0)
            {
                continue;
            }
            var fit = Fit([.. train.Select(i => rows[i])], [.. train.Select(i => outcomes[i])], penalty);
            loss += held.Sum(i => Math.Pow(fit.Predict(rows[i]) - outcomes[i], 2));
        }
        return loss;
    }

    private static Matrix<double> Design(IReadOnlyList<double[]> rows)
    {
        var width = rows[0].Length + 1;
        return Matrix<double>.Build.Dense(rows.Count, width, (r, c) => c == 0 ? 1.0 : rows[r][c - 1]);
    }
}

/// <summary>A fitted logistic model: intercept, one weight per feature, and the penalty it was fitted with.</summary>
public sealed record LogisticFit(double Intercept, IReadOnlyList<double> Weights, double Penalty)
{
    public double Predict(IReadOnlyList<double> row)
    {
        var z = Intercept;
        for (var i = 0; i < Weights.Count; i++)
        {
            z += Weights[i] * row[i];
        }
        return PenalisedLogistic.Sigmoid(z);
    }
}
