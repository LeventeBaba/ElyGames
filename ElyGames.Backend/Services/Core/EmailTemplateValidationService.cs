using System.Text.RegularExpressions;
using AngleSharp.Dom;
using AngleSharp.Html.Dom;
using AngleSharp.Html.Parser;
using ElyGames.Backend.Abstractions.Services.Core;
using ElyGames.Backend.Constants;
using ElyGames.Backend.Internals.EmailTemplates;
using ElyGames.Backend.Models;
using static ElyGames.Backend.Constants.EmailTemplateConstants;

namespace ElyGames.Backend.Services.Core;

public sealed class EmailTemplateValidationService : IEmailTemplateValidationService
{
    private static readonly Regex PlaceholderPattern = new(@"\{\{[A-Za-z0-9]+\}\}|\{\{|\}\}",
        RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);
    private static readonly Regex DocumentStart = new(@"\A(?:\s+|<!--[\s\S]*?-->)*(?:<!doctype\b|<html\b|<head\b|<body\b)",
        RegexOptions.CultureInvariant | RegexOptions.IgnoreCase | RegexOptions.NonBacktracking);


    public EmailTemplateValidationResult Validate(EmailTemplate template)
    {
        var body = ValidateBody(template.Type, template.Body);
        return new EmailTemplateValidationResult(
            body.HasInvalidHtml,
            body.HasInvalidPlaceholders || PlaceholderPattern.IsMatch(template.Subject),
            !IsValidName(template.Name) || !IsValidSubjectMetadata(template.Subject));
    }


    public bool IsValidName(string name)
    {
        return !string.IsNullOrWhiteSpace(name) && name.Length <= DataLengthConstants.EmailTemplateNameMaxLength;
    }


    public bool IsValidSubject(string subject)
    {
        return IsValidSubjectMetadata(subject) && !PlaceholderPattern.IsMatch(subject);
    }


    public EmailTemplateBodyValidationResult ValidateBody(EmailTemplateType type, string body)
    {
        string[] required = type switch
        {
            EmailTemplateType.RegistrationConfirmation or EmailTemplateType.PasswordReset =>
                [CodePlaceholder, ExpiryPlaceholder, ActionPlaceholder],
            EmailTemplateType.PasswordResetSuccessful => [ResetAtPlaceholder],
            EmailTemplateType.RegistrationSuccess => [],
            _ => throw new InvalidOperationException($"Unsupported email template type {type}.")
        };

        var invalidPlaceholders = false;

        // Mark exact source tokens so entity-encoded or parser-normalized lookalikes cannot satisfy a requirement.
        var markerPrefix = Guid.NewGuid().ToString("N");
        var markers = required.ToDictionary(token => token, token => "{{" + markerPrefix + token[2..]);
        var unmatched = markers.Values.ToDictionary(marker => marker, _ => 0);
        var markedBody = PlaceholderPattern.Replace(body, match =>
        {
            if (!markers.TryGetValue(match.Value, out var marker))
            {
                invalidPlaceholders = true;
                return match.Value;
            }

            if (match.Value == ActionPlaceholder && !IsQuoted(body, match))
            {
                invalidPlaceholders = true;
            }

            unmatched[marker]++;
            return marker;
        });

        invalidPlaceholders |= unmatched.Values.Contains(0);
        var invalidHtml = string.IsNullOrWhiteSpace(body);
        if (!invalidHtml)
        {
            var parser = new HtmlParser();
            parser.Error += (_, _) => invalidHtml = true;

            // Use the document parser's error reporting for both documents and body fragments.
            var source = DocumentStart.IsMatch(body)
                ? markedBody
                : "<!doctype html><html><head><title></title></head><body>" + markedBody + "</body></html>";
            var document = parser.ParseDocument(source);
            if (document.Body is { } parsedBody)
            {
                CountPlacedMarkers(parsedBody.ChildNodes, markers.GetValueOrDefault(ActionPlaceholder), unmatched);
            }
            else
            {
                invalidHtml = true;
            }
        }

        return new EmailTemplateBodyValidationResult(invalidHtml,
            invalidPlaceholders || unmatched.Values.Any(count => count != 0));
    }


    private bool IsValidSubjectMetadata(string subject)
    {
        return !string.IsNullOrWhiteSpace(subject) && subject.Length <= DataLengthConstants.EmailTemplateSubjectMaxLength
            && subject.IndexOfAny(['\r', '\n']) < 0;
    }


    private bool IsQuoted(string body, Match match)
    {
        var end = match.Index + match.Length;
        return match.Index > 0 && end < body.Length
            && body[match.Index - 1] is '\'' or '"'
            && body[match.Index - 1] == body[end];
    }


    private void CountPlacedMarkers(IEnumerable<INode> nodes, string? actionMarker, Dictionary<string, int> unmatched)
    {
        foreach (var node in nodes)
        {
            if (node is IText text)
            {
                foreach (Match match in PlaceholderPattern.Matches(text.Data))
                {
                    if (match.Value != actionMarker && unmatched.ContainsKey(match.Value))
                    {
                        unmatched[match.Value]--;
                    }
                }

                continue;
            }

            if (node is not IHtmlElement element
                || element.LocalName is "script" or "style" or "template" or "title" or "noscript" or "iframe" or "textarea")
            {
                continue;
            }

            if (actionMarker is not null && element is IHtmlAnchorElement && element.GetAttribute("href") == actionMarker)
            {
                unmatched[actionMarker]--;
            }

            CountPlacedMarkers(element.ChildNodes, actionMarker, unmatched);
        }
    }
}
