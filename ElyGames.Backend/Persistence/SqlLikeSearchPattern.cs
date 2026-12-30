using System.Text;

namespace ElyGames.Backend.Persistence;

internal static class SqlLikeSearchPattern
{
    public const char EscapeCharacter = '~';


    public static string CreateContainsPattern(string expression)
    {
        var pattern = new StringBuilder(expression.Length + 2).Append('%');
        for (var index = 0; index < expression.Length; index++)
        {
            var character = expression[index];
            switch (character)
            {
                case '\\' when index + 1 < expression.Length && expression[index + 1] is '\\' or '*' or '?':
                    pattern.Append(expression[++index]);
                    break;
                case '*':
                    pattern.Append('%');
                    break;
                case '?':
                    pattern.Append('_');
                    break;
                case '%' or '_' or '[' or EscapeCharacter:
                    pattern.Append(EscapeCharacter).Append(character);
                    break;
                default:
                    pattern.Append(character);
                    break;
            }
        }

        return pattern.Append('%').ToString();
    }
}
