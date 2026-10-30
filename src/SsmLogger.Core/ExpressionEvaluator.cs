using System.Globalization;

namespace SsmLogger.Core;

/// <summary>
/// Works out simple formulas, like "32+9*(x-40)/5".
/// Supports numbers (7.8125e-3 and 1.0E+2 too), x, + - * /, brackets, and a leading minus sign.
/// </summary>
/// <remarks>
/// This is a tiny "recursive descent" parser. Each method handles one level of
/// operator precedence, and calls the next level down to get its operands:
///
///     Expression = Term   { ("+" | "-") Term }
///     Term       = Factor { ("*" | "/") Factor }
///     Factor     = number | "x" | "(" Expression ")" | "-" Factor
///
/// That's why 1+2*3 gives 7: Term handles 2*3 before Expression does the +.
/// </remarks>
public sealed class ExpressionEvaluator
{
    private readonly string _text;
    private readonly double _x;
    private int _position;

    private ExpressionEvaluator(string text, double x)
    {
        _text = text;
        _x = x;
    }

    public static double Evaluate(string expression, double x)
    {
        var evaluator = new ExpressionEvaluator(expression.Replace(" ", ""), x);
        double result = evaluator.ParseExpression();

        if (evaluator._position != evaluator._text.Length)
        {
            throw new FormatException($"Unexpected '{evaluator._text[evaluator._position]}' in \"{expression}\".");
        }

        return result;
    }

    private double ParseExpression()
    {
        double value = ParseTerm();
        while (true)
        {
            if (TryRead('+'))
            {
                value += ParseTerm();
            }
            else if (TryRead('-'))
            {
                value -= ParseTerm();
            }
            else
            {
                return value;
            }
        }
    }

    private double ParseTerm()
    {
        double value = ParseFactor();
        while (true)
        {
            if (TryRead('*'))
            {
                value *= ParseFactor();
            }
            else if (TryRead('/'))
            {
                value /= ParseFactor();
            }
            else
            {
                return value;
            }
        }
    }

    private double ParseFactor()
    {
        if (TryRead('-'))
        {
            return -ParseFactor();
        }

        if (TryRead('x'))
        {
            return _x;
        }

        if (TryRead('('))
        {
            double value = ParseExpression();
            if (!TryRead(')'))
            {
                throw new FormatException($"Missing ')' in \"{_text}\".");
            }
            return value;
        }

        // Otherwise it must be a number, like 14.7 or .0001220703
        int start = _position;
        while (_position < _text.Length && (char.IsDigit(_text[_position]) || _text[_position] == '.'))
        {
            _position++;
        }

        if (start == _position)
        {
            throw new FormatException($"Expected a number at position {start} in \"{_text}\".");
        }

        // ROM definitions often write numbers with an exponent: 7.8125e-3 is 0.0078125.
        // Some write it as 1.0E-4 or 1e+2, which mean the same.
        if (TryRead('e') || TryRead('E'))
        {
            // The exponent's own sign, if it has one.
            if (!TryRead('-'))
            {
                TryRead('+');
            }
            int exponentStart = _position;
            while (_position < _text.Length && char.IsDigit(_text[_position]))
            {
                _position++;
            }

            if (exponentStart == _position)
            {
                throw new FormatException($"Expected the exponent's digits at position {exponentStart} in \"{_text}\".");
            }
        }

        return double.Parse(_text.AsSpan(start, _position - start), NumberStyles.Float, CultureInfo.InvariantCulture);
    }

    private bool TryRead(char c)
    {
        if (_position < _text.Length && _text[_position] == c)
        {
            _position++;
            return true;
        }

        return false;
    }
}
