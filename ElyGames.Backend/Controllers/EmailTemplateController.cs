using ElyGames.Backend.Abstractions.Services.Core;
using ElyGames.Backend.Internals;
using ElyGames.Backend.Internals.EmailTemplates;
using ElyGames.Backend.Requests.EmailTemplates;
using ElyGames.Backend.Responses.EmailTemplates;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ElyGames.Backend.Controllers;

[ApiController]
[Route("ElyGames/[controller]")]
[ResponseCache(Location = ResponseCacheLocation.None, NoStore = true)]
[Authorize(Roles = nameof(UserRole.SuperAdmin))]
public sealed class EmailTemplateController : ControllerBase
{
    private readonly IEmailTemplateService _emailTemplateService;
    private readonly IRequestValidationService _requestValidationService;


    public EmailTemplateController(IEmailTemplateService emailTemplateService,
        IRequestValidationService requestValidationService)
    {
        _emailTemplateService = emailTemplateService;
        _requestValidationService = requestValidationService;
    }




    [HttpGet("GetEmailTemplatesStatus")]
    [ProducesResponseType<EmailTemplatesStatusResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> GetEmailTemplatesStatus(CancellationToken ct)
    {
        var status = await _emailTemplateService.GetEmailTemplatesStatusAsync(ct);
        return Ok(status);
    }


    [HttpPost("SearchEmailTemplates")]
    [ProducesResponseType<EmailTemplateSearchResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> SearchEmailTemplates(EmailTemplateSearchRequest request, CancellationToken ct)
    {
        if (!_requestValidationService.Validate(request))
        {
            return BadRequest();
        }

        return Ok(await _emailTemplateService.SearchEmailTemplatesAsync(request, ct));
    }


    [HttpGet("GetSearchOptions")]
    [ProducesResponseType<EmailTemplateSearchOptionsResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public IActionResult GetSearchOptions()
    {
        return Ok(_emailTemplateService.GetSearchOptions());
    }


    [HttpGet("GetEmailTemplateById/{id:guid}")]
    [ProducesResponseType<EmailTemplateDetailResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetEmailTemplateById(Guid id, CancellationToken ct)
    {
        var template = await _emailTemplateService.GetEmailTemplateByIdAsync(id, ct);
        return template is null ? NotFound() : Ok(template);
    }


    [HttpPut("SetActiveById/{id:guid}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> SetActiveById(Guid id, CancellationToken ct)
    {
        return ToMutationResponse(await _emailTemplateService.SetActiveByIdAsync(id, ct));
    }


    [HttpPatch("UpdateById/{id:guid}")]
    [ProducesResponseType<EmailTemplateDetailResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> UpdateById(Guid id, UpdateEmailTemplateRequest request, CancellationToken ct)
    {
        if (!_requestValidationService.Validate(request))
        {
            return ValidationProblem(detail: "Provide at least one of name, subject, or body.", statusCode: StatusCodes.Status400BadRequest);
        }

        return ToMutationResponse(await _emailTemplateService.UpdateByIdAsync(id, request, ct));
    }


    [HttpDelete("DeleteById/{id:guid}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> DeleteById(Guid id, CancellationToken ct)
    {
        return ToMutationResponse(await _emailTemplateService.DeleteByIdAsync(id, ct));
    }


    [HttpPost("CreateEmailTemplate")]
    [ProducesResponseType<EmailTemplateResponse>(StatusCodes.Status201Created)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> CreateEmailTemplate(CreateEmailTemplateRequest request, CancellationToken ct)
    {
        if (!_requestValidationService.Validate(request))
        {
            return ValidationProblem(detail: "Provide the name, subject, body, and a supported type and language.",
                statusCode: StatusCodes.Status400BadRequest);
        }

        var (template, errors) = await _emailTemplateService.CreateEmailTemplateAsync(request, ct);
        if (template is null)
        {
            return ValidationProblem(new ValidationProblemDetails(errors) { Status = StatusCodes.Status400BadRequest });
        }

        return CreatedAtAction(nameof(GetEmailTemplateById), new { id = template.Id }, template);
    }


    [HttpGet("GetCreateEmailTemplateOptions")]
    [ProducesResponseType<CreateEmailTemplateOptionsResponse>(StatusCodes.Status200OK)]
    public IActionResult GetCreateEmailTemplateOptions()
    {
        return Ok(_emailTemplateService.GetCreateEmailTemplateOptions());
    }


    [HttpPost("ResetToDefault")]
    [ProducesResponseType<ResetEmailTemplatesToDefaultResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> ResetToDefault(ResetEmailTemplateRequest request, CancellationToken ct)
    {
        if (!_requestValidationService.Validate(request))
        {
            return ValidationProblem(detail: "Provide a supported template type and language when setting a filter.",
                statusCode: StatusCodes.Status400BadRequest);
        }

        return Ok(await _emailTemplateService.ResetToDefaultAsync(request, ct));
    }


    private IActionResult ToMutationResponse(EmailTemplateMutationResult result)
    {
        return result.Status switch
        {
            EmailTemplateMutationStatus.Succeeded when result.Template is not null => Ok(result.Template),
            EmailTemplateMutationStatus.Succeeded => NoContent(),
            EmailTemplateMutationStatus.NotFound => NotFound(),
            EmailTemplateMutationStatus.Conflict => Problem(detail: result.Detail, statusCode: StatusCodes.Status409Conflict),
            EmailTemplateMutationStatus.InvalidChanges when result.Errors is not null =>
                ValidationProblem(new ValidationProblemDetails(result.Errors) { Status = StatusCodes.Status400BadRequest }),
            _ => throw new InvalidOperationException($"Unexpected email template mutation result: {result.Status}.")
        };
    }
}
