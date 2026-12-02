using AuxiliumSoftware.AuxiliumServices.API.Common.Authorisation.Enumerators;
using AuxiliumSoftware.AuxiliumServices.API.Common.ControllerBases;
using AuxiliumSoftware.AuxiliumServices.API.Models;
using AuxiliumSoftware.AuxiliumServices.API.Models.Case;
using AuxiliumSoftware.AuxiliumServices.Common.EntityFramework;
using AuxiliumSoftware.AuxiliumServices.Common.EntityFramework.EntityModels;
using AuxiliumSoftware.AuxiliumServices.Common.EntityFramework.Enumerators;
using AuxiliumSoftware.AuxiliumServices.Common.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace AuxiliumSoftware.AuxiliumServices.API.Controllers;

[ApiController]
[Route("/api/v3/cases/{caseId:guid}/todos")]
[Tags("Cases")]
public class SingleCaseTodoController : LoggedInControllerBase
{
    private readonly ICaseDocumentService _caseDocService;

    public SingleCaseTodoController(
        ISystemSettingsService systemSettingsService,
        IConfiguration configuration,
        AuxiliumDbContext db,
        IWebApplicationFirewallService waf,
        ILogger<SingleCaseTodoController> logger,
        ITotpService totpService,

        ICaseDocumentService caseDocService
        )
        : base(systemSettingsService, configuration, db, waf, logger, totpService)
    {
        _caseDocService = caseDocService;
    }

    [HttpPost("")]
    [ProducesResponseType(typeof(TodoResponseModel), StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status500InternalServerError)]
    public async Task<ActionResult<TodoResponseModel>> CreateTodo(
        Guid caseId,
        [FromBody] TodoCreationRequestModel request
    )
    {
        try
        {
            var (user, _, error) = await RequireCaseCapabilityAsync(
                caseId,
                CaseCapabilityEnum.ManageTodos,
                "You don't have permission to add todos to this case"
            );
            if (error != null) return error;

            var assigneeError = await ValidateAssigneeAsync(caseId, request.AssignedTo);
            if (assigneeError != null) return assigneeError;

            // create the todo
            var todo = await _caseDocService.CreateTodoAsync(
                caseId: caseId,
                summary: request.Summary,
                description: request.Description,
                priority: request.Priority,
                createdBy: user!.Id,
                dueDate: request.DueDate,
                assignedTo: request.AssignedTo,
                reminder: request.Reminder
            );

            return StatusCode(StatusCodes.Status201Created, new TodoResponseModel
            {
                Id = todo.Id,
                CaseId = caseId,
                Summary = todo.Summary,
                Description = todo.Description,
                Status = todo.Status,
                Priority = todo.Priority,
                CreatedAt = todo.CreatedAtUtc,
                CreatedBy = todo.CreatedByUserId,
                DueDate = todo.DueDate,
                CompletedAt = todo.CompletedAtUtc,
                CompletedBy = todo.CompletedByUserId,
                AssignedTo = todo.AssignedToUserId,
                CompletionNote = todo.CompletionNote
            });
        }
        catch (KeyNotFoundException ex)
        {
            this.Logger.LogWarning(ex, "Case not found: {CaseId}", caseId);
            return StatusCode(StatusCodes.Status404NotFound, new FailureResponseModel { Detail = "Case not found" });
        }
        catch (Exception ex)
        {
            this.Logger.LogError(ex, "Failed to create todo in case {CaseId}", caseId);
            return StatusCode(StatusCodes.Status500InternalServerError, new FailureResponseModel { Detail = "Failed to create todo" });
        }
    }

    [HttpPatch("{todoId:guid}")]
    [ProducesResponseType(typeof(SuccessResponseModel), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status500InternalServerError)]
    public async Task<ActionResult<SuccessResponseModel>> UpdateTodo(
        Guid caseId,
        Guid todoId,
        [FromBody] TodoUpdateRequestModel request
    )
    {
        try
        {
            var (user, _, error) = await RequireCaseCapabilityAsync(
                caseId,
                CaseCapabilityEnum.ManageTodos,
                "You don't have permission to update todos for this case"
            );
            if (error != null) return error;

            var assigneeError = await ValidateAssigneeAsync(caseId, request.AssignedTo);
            if (assigneeError != null) return assigneeError;

            // update the todo
            await _caseDocService.UpdateTodoAsync(
                caseId: caseId,
                todoId: todoId,
                actorUserId: user!.Id,
                summary: request.Summary,
                description: request.Description,
                priority: request.Priority,
                dueDate: request.DueDate,
                assignedTo: request.AssignedTo,
                reminder: request.Reminder
            );

            // update status is set
            if (request.Status.HasValue)
            {
                await _caseDocService.UpdateTodoStatusAsync(
                    caseId: caseId,
                    todoId: todoId,
                    actorUserId: user!.Id,
                    newStatus: request.Status.Value,
                    completedBy: request.Status == TodoStatusEnum.Completed ? user!.Id : null,
                    completionNotes: request.CompletionNote
                );
            }

            return StatusCode(StatusCodes.Status200OK, new SuccessResponseModel());
        }
        catch (KeyNotFoundException)
        {
            return StatusCode(StatusCodes.Status404NotFound, new FailureResponseModel { Detail = "Todo not found" });
        }
        catch (Exception ex)
        {
            this.Logger.LogError(ex, "Failed to update todo {TodoId}", todoId);
            return StatusCode(StatusCodes.Status500InternalServerError, new FailureResponseModel { Detail = "Failed to update todo" });
        }
    }

    [HttpDelete("{todoId:guid}")]
    [ProducesResponseType(typeof(SuccessResponseModel), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status500InternalServerError)]
    public async Task<ActionResult<SuccessResponseModel>> DeleteTodo(
        Guid caseId,
        Guid todoId
    )
    {
        try
        {
            var (user, _, error) = await RequireCaseCapabilityAsync(
                caseId,
                CaseCapabilityEnum.ManageTodos,
                "Only case workers and admins can delete todos"
            );
            if (error != null) return error;

            // delete the todo
            await _caseDocService.DeleteTodoAsync(
                caseId: caseId,
                todoId: todoId,
                actorUserId: user!.Id
            );

            return StatusCode(StatusCodes.Status200OK, new SuccessResponseModel());
        }
        catch (KeyNotFoundException)
        {
            return StatusCode(StatusCodes.Status404NotFound, new FailureResponseModel { Detail = "Todo not found" });
        }
        catch (Exception ex)
        {
            this.Logger.LogError(ex, "Failed to delete todo {TodoId}", todoId);
            return StatusCode(StatusCodes.Status500InternalServerError, new FailureResponseModel { Detail = "Failed to delete todo" });
        }
    }

    private async Task<ActionResult?> ValidateAssigneeAsync(Guid caseId, Guid? assigneeUserId)
    {
        if (assigneeUserId == null)
            return null;

        var isOnCase =
            await Db.CaseWorkers.AnyAsync(cw => cw.CaseId == caseId && cw.UserId == assigneeUserId) ||
            await Db.CaseClients.AnyAsync(cc => cc.CaseId == caseId && cc.UserId == assigneeUserId);

        if (!isOnCase)
        {
            return StatusCode(StatusCodes.Status400BadRequest, new FailureResponseModel
            {
                Detail = "Todos can only be assigned to a worker or client on this case"
            });
        }

        return null;
    }
}
