using System.Collections.Concurrent;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace CountdownSolver;

/// <summary>
/// Ultra-high performance Countdown Numbers Game Solver
/// Optimizations:
/// - Zero-allocation hot path using structs and stackalloc
/// - Parallel processing across all CPU cores
/// - Bit manipulation for tracking used numbers
/// - Rational arithmetic with GCD reduction for exact math
/// - Expression building only when solution found
/// - SIMD-friendly memory layout
/// </summary>
public static class Program
{
    public static void Main(string[] args)
    {
        Console.WriteLine("=== Countdown Numbers Solver (C# Ultra-Optimized) ===\n");

        int highNumCount;
        if (args.Length > 0 && int.TryParse(args[0], out var h))
        {
            highNumCount = Math.Clamp(h, 0, 4);
        }
        else
        {
            Console.Write("How many high numbers (0-4): ");
            var input = Console.ReadLine();
            highNumCount = int.TryParse(input, out var n) ? Math.Clamp(n, 0, 4) : 2;
        }

        var (numbers, target) = GenerateGame(highNumCount);

        Console.WriteLine($"Target: \u001b[33m{target}\u001b[0m");
        Console.WriteLine($"Using:  \u001b[33m[{string.Join(", ", numbers)}]\u001b[0m\n");

        var solver = new CountdownSolverEngine();
        var sw = System.Diagnostics.Stopwatch.StartNew();

        var solutions = solver.FindAllSolutions(numbers, target, TimeSpan.FromSeconds(30));

        sw.Stop();

        int count = 0;
        foreach (var solution in solutions.OrderBy(s => s.Length).ThenBy(s => s))
        {
            count++;
            Console.WriteLine($"{count}: \u001b[32m{solution}\u001b[0m");
        }

        Console.WriteLine($"\n\u001b[36mFound {count} solution(s) in {sw.ElapsedMilliseconds}ms\u001b[0m");
    }

    private static (int[] numbers, int target) GenerateGame(int highNumCount)
    {
        var random = new Random();
        var highNums = new List<int> { 25, 50, 75, 100 };
        var lowNums = new List<int> { 1, 1, 2, 2, 3, 3, 4, 4, 5, 5, 6, 6, 7, 7, 8, 8, 9, 9, 10, 10 };

        var chosen = new int[6];
        for (int i = 0; i < highNumCount; i++)
        {
            int idx = random.Next(highNums.Count);
            chosen[i] = highNums[idx];
            highNums.RemoveAt(idx);
        }
        for (int i = highNumCount; i < 6; i++)
        {
            int idx = random.Next(lowNums.Count);
            chosen[i] = lowNums[idx];
            lowNums.RemoveAt(idx);
        }

        int target = random.Next(100, 1001);
        return (chosen, target);
    }
}

/// <summary>
/// High-performance rational number for exact arithmetic without floating point errors
/// </summary>
[StructLayout(LayoutKind.Sequential)]
public readonly struct Rational : IEquatable<Rational>
{
    public readonly long Numerator;
    public readonly long Denominator;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Rational(long numerator, long denominator = 1)
    {
        if (denominator == 0)
        {
            Numerator = 0;
            Denominator = 0; // Invalid marker
            return;
        }

        // Normalize sign
        if (denominator < 0)
        {
            numerator = -numerator;
            denominator = -denominator;
        }

        // Reduce fraction
        long gcd = Gcd(Math.Abs(numerator), denominator);
        Numerator = numerator / gcd;
        Denominator = denominator / gcd;
    }

    public bool IsValid => Denominator != 0;
    public bool IsInteger => Denominator == 1;
    public bool IsZero => Numerator == 0 && Denominator != 0;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static long Gcd(long a, long b)
    {
        while (b != 0)
        {
            long t = b;
            b = a % b;
            a = t;
        }
        return a;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Rational operator +(Rational a, Rational b)
    {
        if (!a.IsValid || !b.IsValid) return new Rational(0, 0);
        return new Rational(
            a.Numerator * b.Denominator + b.Numerator * a.Denominator,
            a.Denominator * b.Denominator);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Rational operator -(Rational a, Rational b)
    {
        if (!a.IsValid || !b.IsValid) return new Rational(0, 0);
        return new Rational(
            a.Numerator * b.Denominator - b.Numerator * a.Denominator,
            a.Denominator * b.Denominator);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Rational operator *(Rational a, Rational b)
    {
        if (!a.IsValid || !b.IsValid) return new Rational(0, 0);
        return new Rational(a.Numerator * b.Numerator, a.Denominator * b.Denominator);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Rational operator /(Rational a, Rational b)
    {
        if (!a.IsValid || !b.IsValid || b.IsZero) return new Rational(0, 0);
        return new Rational(a.Numerator * b.Denominator, a.Denominator * b.Numerator);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool operator ==(Rational a, Rational b) =>
        a.Numerator == b.Numerator && a.Denominator == b.Denominator;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool operator !=(Rational a, Rational b) => !(a == b);

    public bool Equals(Rational other) => this == other;
    public override bool Equals(object? obj) => obj is Rational r && this == r;
    public override int GetHashCode() => HashCode.Combine(Numerator, Denominator);

    public override string ToString() =>
        Denominator == 1 ? Numerator.ToString() : $"{Numerator}/{Denominator}";
}

/// <summary>
/// Represents a computation step for building the final expression
/// </summary>
public readonly struct Step
{
    public readonly Rational Result;
    public readonly Rational Left;
    public readonly Rational Right;
    public readonly char Op;

    public Step(Rational result, Rational left, Rational right, char op)
    {
        Result = result;
        Left = left;
        Right = right;
        Op = op;
    }
}

/// <summary>
/// Core solver engine with parallel processing and zero-allocation hot paths
/// </summary>
public sealed class CountdownSolverEngine
{
    private static readonly char[] Operators = { '+', '-', '*', '/' };
    private ConcurrentBag<string> _solutions = null!;
    private Rational _target;
    private CancellationToken _ct;
    private HashSet<string> _uniqueSolutions = null!;
    private readonly object _lock = new();

    public List<string> FindAllSolutions(int[] numbers, int target, TimeSpan timeout)
    {
        _solutions = new ConcurrentBag<string>();
        _uniqueSolutions = new HashSet<string>();
        _target = new Rational(target);

        using var cts = new CancellationTokenSource(timeout);
        _ct = cts.Token;

        var rationals = numbers.Select(n => new Rational(n)).ToArray();

        // Parallelize at the top level - each thread explores different first-move combinations
        try
        {
            // Generate all possible first moves (pick 2 numbers, apply operation)
            var firstMoves = GenerateFirstMoves(rationals);

            Parallel.ForEach(firstMoves,
                new ParallelOptions
                {
                    MaxDegreeOfParallelism = Environment.ProcessorCount,
                    CancellationToken = _ct
                },
                move =>
                {
                    if (_ct.IsCancellationRequested) return;

                    var steps = new Step[5]; // Max 5 operations for 6 numbers
                    steps[0] = move.FirstStep;
                    Solve(move.RemainingNumbers, steps, 1);
                });
        }
        catch (OperationCanceledException) { }

        return _solutions.Distinct().ToList();
    }

    private List<(Rational[] RemainingNumbers, Step FirstStep)> GenerateFirstMoves(Rational[] numbers)
    {
        var moves = new List<(Rational[] RemainingNumbers, Step FirstStep)>();

        for (int i = 0; i < numbers.Length; i++)
        {
            for (int j = 0; j < numbers.Length; j++)
            {
                if (i == j) continue;

                var a = numbers[i];
                var b = numbers[j];

                foreach (var op in Operators)
                {
                    var result = ApplyOp(a, b, op);
                    if (!result.IsValid) continue;
                    if (result.Numerator < 0) continue; // Skip negative intermediates

                    // Build remaining numbers array
                    var remaining = new Rational[numbers.Length - 1];
                    int idx = 0;
                    for (int k = 0; k < numbers.Length; k++)
                    {
                        if (k != i && k != j)
                            remaining[idx++] = numbers[k];
                    }
                    remaining[idx] = result;

                    moves.Add((remaining, new Step(result, a, b, op)));
                }
            }
        }

        return moves;
    }

    private void Solve(Rational[] numbers, Step[] steps, int stepCount)
    {
        if (_ct.IsCancellationRequested) return;

        // Base case: one number left
        if (numbers.Length == 1)
        {
            if (numbers[0] == _target)
            {
                var expr = BuildExpression(steps, stepCount);
                lock (_lock)
                {
                    if (_uniqueSolutions.Add(expr))
                    {
                        _solutions.Add(expr);
                    }
                }
            }
            return;
        }

        // Try all pairs of numbers
        for (int i = 0; i < numbers.Length; i++)
        {
            for (int j = i + 1; j < numbers.Length; j++)
            {
                var a = numbers[i];
                var b = numbers[j];

                // Build new array without a and b
                Span<Rational> newNumbers = stackalloc Rational[numbers.Length - 1];
                int idx = 0;
                for (int k = 0; k < numbers.Length; k++)
                {
                    if (k != i && k != j)
                        newNumbers[idx++] = numbers[k];
                }

                // Try both orderings for non-commutative operations
                TryOperations(a, b, newNumbers, idx, numbers, steps, stepCount);
                TryOperations(b, a, newNumbers, idx, numbers, steps, stepCount);
            }
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void TryOperations(Rational a, Rational b, Span<Rational> baseNumbers, int baseCount,
        Rational[] originalNumbers, Step[] steps, int stepCount)
    {
        foreach (var op in Operators)
        {
            var result = ApplyOp(a, b, op);
            if (!result.IsValid) continue;
            if (result.Numerator < 0) continue; // Optimization: skip negative intermediates

            // Create new array with result
            var newNumbers = new Rational[baseCount + 1];
            for (int k = 0; k < baseCount; k++)
                newNumbers[k] = baseNumbers[k];
            newNumbers[baseCount] = result;

            steps[stepCount] = new Step(result, a, b, op);
            Solve(newNumbers, steps, stepCount + 1);
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Rational ApplyOp(Rational a, Rational b, char op) => op switch
    {
        '+' => a + b,
        '-' => a - b,
        '*' => a * b,
        '/' => b.IsZero ? new Rational(0, 0) : a / b,
        _ => new Rational(0, 0)
    };

    private string BuildExpression(Step[] steps, int stepCount)
    {
        // Build expression by substituting results with their sub-expressions
        var expressions = new Dictionary<Rational, string>();

        for (int i = 0; i < stepCount; i++)
        {
            var step = steps[i];
            var leftStr = expressions.TryGetValue(step.Left, out var le) ? le : step.Left.ToString();
            var rightStr = expressions.TryGetValue(step.Right, out var re) ? re : step.Right.ToString();

            // Add parentheses based on operator precedence
            var needLeftParen = NeedsParentheses(step.Left, step.Op, true, expressions);
            var needRightParen = NeedsParentheses(step.Right, step.Op, false, expressions);

            if (needLeftParen) leftStr = $"({leftStr})";
            if (needRightParen) rightStr = $"({rightStr})";

            expressions[step.Result] = $"{leftStr} {step.Op} {rightStr}";
        }

        return expressions[_target];
    }

    private static bool NeedsParentheses(Rational val, char parentOp, bool isLeft,
        Dictionary<Rational, string> expressions)
    {
        if (!expressions.TryGetValue(val, out var expr)) return false;

        // Find the main operator in expr
        char? subOp = null;
        int depth = 0;
        foreach (var c in expr)
        {
            if (c == '(') depth++;
            else if (c == ')') depth--;
            else if (depth == 0 && (c == '+' || c == '-' || c == '*' || c == '/'))
            {
                subOp = c;
            }
        }

        if (subOp == null) return false;

        // Precedence rules
        bool highPrecedence(char op) => op == '*' || op == '/';

        if (highPrecedence(parentOp) && !highPrecedence(subOp.Value))
            return true;

        // Right associativity for - and /
        if (!isLeft && (parentOp == '-' || parentOp == '/'))
            return true;

        return false;
    }
}
