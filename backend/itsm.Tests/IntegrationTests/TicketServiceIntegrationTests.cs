using System.Security.Claims;
using System.Text;
using System.Text.Json;
using itsm.Application.Common.Models;
using itsm.Domain.Constants;
using itsm.Domain.Entities;
using itsm.Infrastructure.Persistence;
using itsm.Infrastructure.Persistence.Services;
using itsm.WebApi.Controllers;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;

namespace itsm.Tests.IntegrationTests;

[Collection(TicketServiceTestCollection.Name)]
public sealed class TicketServiceIntegrationTests(TicketServiceFixture fixture)
{
    [Fact]
    public async Task WorkflowPersistsBranchesAndPreventsDeadEnds()
    {
        await using var scope = await fixture.CreateScopeAsync();
        var settings = new ServiceDeskSettingsService(scope.Db);
        var current = await settings.GetAsync(true);
        var edges = current.StatusTransitions!;
        edges["В работе"] = ["Проверка", "Согласование"];
        edges["Согласование"] = ["Проверка"];
        var request = new UpdateServiceDeskSettingsRequest
        {
            Statuses = [..current.Statuses!, new WorkflowStatus(null, "Согласование", true)],
            StatusTransitions = edges
        };
        var saved = await settings.UpdateAsync(request, true);
        var custom = Assert.Single(saved.Statuses!, status => status.Name == "Согласование");
        Assert.True(custom.PausesSla);
        var service = CreateService(scope);
        var actor = await CreateUserAsync(scope.Db, "agent");
        var ticket = await CreateTicketAsync(scope.Db, actor.Id, statusId: 3);
        var moved = await service.ChangeStatusAsync(ticket.Id, new ChangeTicketStatusRequest { StatusId = custom.Id!.Value }, actor.Id, ["agent"]);
        Assert.True(moved!.IsSlaPaused);
        edges["Согласование"] = [];
        request.Statuses = saved.Statuses;
        await Assert.ThrowsAsync<ArgumentException>(() => settings.UpdateAsync(request, true));
        Assert.Contains("Проверка", (await settings.GetAsync(true)).StatusTransitions!["Согласование"]);
    }

    [Fact]
    public async Task TicketLookupsReturnTheBackendStatusTransitionSequence()
    {
        await using var scope = await fixture.CreateScopeAsync();
        var lookups = await CreateService(scope).GetLookupsAsync();

        var standardTransitions = lookups.Transitions
            .Select(item => (item.FromStatusName, item.ToStatusName));
        Assert.Equal(new[]
        {
            ("Открыта", "Ожидает выполнения"),
            ("Ожидает выполнения", "В работе"),
            ("В работе", "Проверка"),
            ("Проверка", "Закрыта")
        }, standardTransitions);
    }

    [Fact]
    public async Task GetFormTemplateWithoutSavedTemplateReturnsBuiltInFields()
    {
        await using var scope = await fixture.CreateScopeAsync();
        var ticketType = await scope.Db.TicketTypes.OrderBy(type => type.Id).FirstAsync();
        var controller = CreateFormTemplatesController(scope.Db, "portal_user");

        var action = await controller.GetByTicketType(ticketType.Id, ct: CancellationToken.None);
        var response = Assert.IsType<FormTemplatesController.FormTemplateResponse>(
            Assert.IsType<OkObjectResult>(action.Result).Value);
        var fields = response.FieldsSchema.GetProperty("fields").EnumerateArray().ToArray();

        Assert.Equal(["subject", "description", "criticality"],
            fields.Select(field => field.GetProperty("id").GetString() ?? string.Empty).ToArray());
        Assert.All(fields, field => Assert.True(field.GetProperty("immutable").GetBoolean()));
    }

    [Fact]
    public async Task FormTemplateCanBeCreatedAndIsUsedWhenCreatingTickets()
    {
        await using var scope = await fixture.CreateScopeAsync();
        var db = scope.Db;
        var ticketType = await db.TicketTypes.OrderBy(type => type.Id).FirstAsync();
        var controller = CreateFormTemplatesController(db);
        var commonSave = await controller.SaveCommon(new FormTemplatesController.SaveFormTemplateRequest
        {
            TicketTypeName = "Общие поля",
            Fields =
            [
                new FormTemplatesController.FormFieldSchemaRequest
                {
                    Id = "location",
                    Name = "Местоположение",
                    Type = "string",
                    Required = true,
                    VisibleToRequester = true
                }
            ]
        }, CancellationToken.None);
        Assert.IsType<OkObjectResult>(commonSave.Result);

        var fields = RequiredBuiltInFields();
        fields.Add(new FormTemplatesController.FormFieldSchemaRequest
        {
            Id = "incident-code",
            Name = "Код инцидента",
            Type = "string",
            Required = false,
            VisibleToRequester = true
        });

        var save = await controller.Save(ticketType.Id, new FormTemplatesController.SaveFormTemplateRequest
        {
            TicketTypeId = ticketType.Id,
            TicketTypeName = ticketType.Name,
            Fields = fields
        }, CancellationToken.None);
        Assert.IsType<OkObjectResult>(save.Result);
        Assert.True(await db.FormTemplates.AnyAsync(template => template.TicketTypeId == ticketType.Id));

        var creator = await CreateUserAsync(db);
        var request = NewTicketRequest(ticketType.Id) with
        {
            CustomFieldsData = JsonDocument.Parse("""{"location":"Москва"}""").RootElement.Clone()
        };
        var ticketService = CreateService(scope);
        var created = await ticketService.CreateAsync(request, creator.Id, isStaff: false, isEngineer: false);

        Assert.Equal("Москва", created.CustomFieldsData!.Value.GetProperty("location").GetString());
        var get = await controller.GetByTicketType(ticketType.Id, ct: CancellationToken.None);
        var response = Assert.IsType<FormTemplatesController.FormTemplateResponse>(
            Assert.IsType<OkObjectResult>(get.Result).Value);
        var schemaFields = response.FieldsSchema.GetProperty("fields").EnumerateArray().ToArray();
        Assert.Contains(schemaFields, field => field.GetProperty("id").GetString() == "location");
        Assert.Contains(schemaFields, field => field.GetProperty("id").GetString() == "incident-code");
    }

    [Fact]
    public async Task RemovingFormFieldClearsExistingTicketValues()
    {
        await using var scope = await fixture.CreateScopeAsync();
        var db = scope.Db;
        var ticketType = await db.TicketTypes.OrderBy(type => type.Id).FirstAsync();
        var controller = CreateFormTemplatesController(db);
        var fields = RequiredBuiltInFields();
        fields.Add(new FormTemplatesController.FormFieldSchemaRequest
        {
            Id = "old-field",
            Name = "Старое поле",
            Type = "string",
            Required = false,
            VisibleToRequester = true
        });
        Assert.IsType<OkObjectResult>((await controller.Save(ticketType.Id, new()
        {
            TicketTypeId = ticketType.Id,
            TicketTypeName = ticketType.Name,
            Fields = fields
        }, CancellationToken.None)).Result);

        var creator = await CreateUserAsync(db);
        var ticket = await CreateService(scope).CreateAsync(NewTicketRequest(ticketType.Id) with
        {
            CustomFieldsData = JsonDocument.Parse("""{"old-field":"value"}""").RootElement.Clone()
        }, creator.Id, isStaff: false, isEngineer: false);
        fields.RemoveAt(fields.Count - 1);

        var save = await controller.Save(ticketType.Id, new()
        {
            TicketTypeId = ticketType.Id,
            TicketTypeName = ticketType.Name,
            Fields = fields
        }, CancellationToken.None);

        Assert.IsType<OkObjectResult>(save.Result);
        var updatedTicket = await db.Tickets.SingleAsync(item => item.Id == ticket.Id);
        Assert.False(updatedTicket.CustomFieldsData!.Value.TryGetProperty("old-field", out _));
    }

    [Fact]
    public async Task AssetFieldCannotBeRemovedWhenAnExistingTicketUsesAnAsset()
    {
        await using var scope = await fixture.CreateScopeAsync();
        var db = scope.Db;
        var ticketType = await db.TicketTypes.OrderBy(type => type.Id).FirstAsync();
        var controller = CreateFormTemplatesController(db);
        var fields = RequiredBuiltInFields();
        fields.Add(new FormTemplatesController.FormFieldSchemaRequest
        {
            Id = "linked-asset",
            Name = "Выбор актива",
            Type = "asset",
            Required = false,
            VisibleToRequester = true
        });
        Assert.IsType<OkObjectResult>((await controller.Save(ticketType.Id, new()
        {
            TicketTypeId = ticketType.Id,
            TicketTypeName = ticketType.Name,
            Fields = fields
        }, CancellationToken.None)).Result);

        var creator = await CreateUserAsync(db);
        var asset = await CreateAssetAsync(db, AssetLifecycleStages.InUse);
        await CreateService(scope).CreateAsync(NewTicketRequest(ticketType.Id, asset.Id) with
        {
            CustomFieldsData = JsonDocument.Parse($$"""{"linked-asset":"{{asset.Id}}"}""").RootElement.Clone()
        }, creator.Id, isStaff: false, isEngineer: false);
        fields.RemoveAt(fields.Count - 1);

        var save = await controller.Save(ticketType.Id, new()
        {
            TicketTypeId = ticketType.Id,
            TicketTypeName = ticketType.Name,
            Fields = fields
        }, CancellationToken.None);

        Assert.IsType<BadRequestObjectResult>(save.Result);
    }

    [Fact]
    public async Task DictionaryFieldUsesTenantDictionaryValuesForRenderingAndValidation()
    {
        await using var scope = await fixture.CreateScopeAsync();
        var db = scope.Db;
        var ticketType = await db.TicketTypes.OrderBy(type => type.Id).FirstAsync();
        var dictionary = new itsm.Domain.Entities.Dictionary
        {
            TenantId = db.CurrentTenantId,
            Code = $"form-{Guid.NewGuid():N}",
            Name = "Локации"
        };
        dictionary.Values.Add(new DictionaryValue { Code = "moscow", Name = "Москва", SortOrder = 1 });
        db.Dictionaries.Add(dictionary);
        await db.SaveChangesAsync();

        var fields = RequiredBuiltInFields();
        fields.Add(new FormTemplatesController.FormFieldSchemaRequest
        {
            Id = "location",
            Name = "Местоположение",
            Type = "dictionary",
            Required = true,
            VisibleToRequester = true,
            DictionaryCode = dictionary.Code
        });
        var controller = CreateFormTemplatesController(db);
        var save = await controller.Save(ticketType.Id, new()
        {
            TicketTypeId = ticketType.Id,
            TicketTypeName = ticketType.Name,
            Fields = fields
        }, CancellationToken.None);
        Assert.IsType<OkObjectResult>(save.Result);

        var get = await controller.GetByTicketType(ticketType.Id, ct: CancellationToken.None);
        var response = Assert.IsType<FormTemplatesController.FormTemplateResponse>(
            Assert.IsType<OkObjectResult>(get.Result).Value);
        var location = response.FieldsSchema.GetProperty("fields").EnumerateArray()
            .Single(field => field.GetProperty("id").GetString() == "location");
        Assert.Equal("Москва", location.GetProperty("options")[0].GetString());

        var creator = await CreateUserAsync(db);
        await Assert.ThrowsAsync<ArgumentException>(() => CreateService(scope).CreateAsync(
            NewTicketRequest(ticketType.Id) with
            {
                CustomFieldsData = JsonDocument.Parse("""{"location":"Неизвестный город"}""").RootElement.Clone()
            },
            creator.Id,
            isStaff: false,
            isEngineer: false));
        var ticket = await CreateService(scope).CreateAsync(
            NewTicketRequest(ticketType.Id) with
            {
                CustomFieldsData = JsonDocument.Parse("""{"location":"Москва"}""").RootElement.Clone()
            },
            creator.Id,
            isStaff: false,
            isEngineer: false);
        Assert.Equal("Москва", ticket.CustomFieldsData!.Value.GetProperty("location").GetString());
    }

    [Fact]
    public async Task CreateTicketPersistsInitialStatusAndAudit()
    {
        await using var scope = await fixture.CreateScopeAsync();
        var service = CreateService(scope);
        await service.UpdateAssignmentSettingAsync(new UpdateAssignmentSettingRequest { Mode = "manual" });
        var creator = await CreateUserAsync(scope.Db);

        var ticket = await service.CreateAsync(
            NewTicketRequest(),
            creator.Id,
            isStaff: false,
            isEngineer: false);

        Assert.Equal("Открыта", ticket.StatusName);
        Assert.Equal(creator.Id, ticket.CreatorId);
        Assert.Equal(creator.Id, ticket.RequesterId);
        Assert.Equal("High", ticket.Priority);
        Assert.Null(ticket.AssigneeId);
        Assert.Equal(ticket.CreatedAt.AddMinutes(60), ticket.SlaReactionDeadline);
        var persistedTicket = await scope.Db.Tickets.SingleAsync(item => item.Id == ticket.Id);
        Assert.Null(persistedTicket.SlaResolutionStartedAt);
        Assert.Null(persistedTicket.SlaResolutionDeadline);
        Assert.True(await scope.Db.TicketAuditLogs.AnyAsync(log =>
            log.TicketId == ticket.Id && log.FieldName == "created"));
    }

    [Fact]
    public async Task CreateTicketAssignsMatchingSlaAndCalculatesDeadlines()
    {
        await using var scope = await fixture.CreateScopeAsync();
        var db = scope.Db;
        var service = CreateService(scope);
        await service.UpdateAssignmentSettingAsync(new UpdateAssignmentSettingRequest { Mode = "manual" });
        var creator = await CreateUserAsync(db);
        var policy = new SlaPolicy
        {
            Name = "High criticality SLA",
            ScheduleType = "24x7",
            ReactionTimeMinutes = 120,
            ResolutionTimeMinutes = 600
        };
        db.SlaPolicies.Add(policy);
        var slaValue = await db.SlaValues.SingleAsync(value =>
            value.TicketTypeId == 1 && value.CriticalityLevelId == 3);
        slaValue.SlaPolicy = policy;
        slaValue.ReactionTimeMinutes = 120;
        slaValue.ResolutionTimeMinutes = 600;
        await db.SaveChangesAsync();

        var response = await service.CreateAsync(
            NewTicketRequest(),
            creator.Id,
            isStaff: false,
            isEngineer: false);
        var ticket = await db.Tickets.SingleAsync(item => item.Id == response.Id);

        Assert.Equal(3, response.CriticalityLevelId);
        Assert.Equal(policy.Id, ticket.SlaPolicyId);
        Assert.Equal(ticket.CreatedAt.AddMinutes(120), ticket.SlaReactionDeadline);
        Assert.Null(ticket.SlaResolutionDeadline);
        Assert.Equal(ticket.CreatedAt, ticket.SlaReactionStartedAt);
        Assert.Null(ticket.SlaResolutionStartedAt);
        Assert.Equal(600, ticket.SlaResolutionTimeMinutes);
        Assert.NotNull(ticket.SlaCalendarSnapshot);

        await service.ChangeStatusAsync(
            response.Id,
            new ChangeTicketStatusRequest { StatusId = 2 },
            creator.Id,
            []);
        ticket = await db.Tickets.SingleAsync(item => item.Id == response.Id);
        Assert.Null(ticket.ActualReactionTime);
        Assert.Null(ticket.SlaResolutionDeadline);
        await service.CreateMessageAsync(
            response.Id,
            new CreateTicketMessageRequest { MessageBody = "Взяли заявку в обработку." },
            creator.Id,
            isStaff: true);
        ticket = await db.Tickets.SingleAsync(item => item.Id == response.Id);
        Assert.Null(ticket.ActualReactionTime);

        await service.ChangeStatusAsync(
            response.Id,
            new ChangeTicketStatusRequest { StatusId = 3 },
            creator.Id,
            []);
        ticket = await db.Tickets.SingleAsync(item => item.Id == response.Id);

        Assert.NotNull(ticket.ActualReactionTime);
        Assert.NotNull(ticket.SlaResolutionStartedAt);
        Assert.Equal(ticket.ActualReactionTime, ticket.SlaResolutionStartedAt);
        Assert.Equal(
            SlaCalendarCalculator.AddWorkingMinutes(
                ticket.SlaResolutionStartedAt.Value,
                600,
                SlaCalendarCalculator.Deserialize(ticket.SlaCalendarSnapshot!)),
            ticket.SlaResolutionDeadline);
        Assert.Null(ticket.ActualResolutionTime);

        await service.ChangeStatusAsync(
            response.Id,
            new ChangeTicketStatusRequest { StatusId = 4 },
            creator.Id,
            []);
        ticket = await db.Tickets.SingleAsync(item => item.Id == response.Id);
        Assert.Null(ticket.ActualResolutionTime);

        await service.ChangeStatusAsync(
            response.Id,
            new ChangeTicketStatusRequest { StatusId = 5 },
            creator.Id,
            []);
        ticket = await db.Tickets.SingleAsync(item => item.Id == response.Id);
        Assert.NotNull(ticket.ActualResolutionTime);
    }

    [Fact]
    public async Task CreateTicketUsesExplicitSlaTimesWithoutMatchingPolicy()
    {
        await using var scope = await fixture.CreateScopeAsync();
        var db = scope.Db;
        var service = CreateService(scope);
        await service.UpdateAssignmentSettingAsync(new UpdateAssignmentSettingRequest { Mode = "manual" });
        var creator = await CreateUserAsync(db);
        var slaValue = await db.SlaValues.SingleAsync(value =>
            value.TicketTypeId == 1 && value.CriticalityLevelId == 3);
        slaValue.SlaPolicyId = null;
        slaValue.ReactionTimeMinutes = 121;
        slaValue.ResolutionTimeMinutes = 601;
        await db.SaveChangesAsync();

        var response = await service.CreateAsync(
            NewTicketRequest(),
            creator.Id,
            isStaff: false,
            isEngineer: false);
        var ticket = await db.Tickets.SingleAsync(item => item.Id == response.Id);

        Assert.Null(ticket.SlaPolicyId);
        Assert.Equal(ticket.CreatedAt.AddMinutes(121), ticket.SlaReactionDeadline);
        Assert.Null(ticket.SlaResolutionDeadline);

        await service.ChangeStatusAsync(
            response.Id,
            new ChangeTicketStatusRequest { StatusId = 2 },
            creator.Id,
            []);
        await service.ChangeStatusAsync(
            response.Id,
            new ChangeTicketStatusRequest { StatusId = 3 },
            creator.Id,
            []);
        ticket = await db.Tickets.SingleAsync(item => item.Id == response.Id);
        Assert.NotNull(ticket.ActualReactionTime);
        Assert.Equal(601, (ticket.SlaResolutionDeadline - ticket.SlaResolutionStartedAt)?.TotalMinutes);
    }

    [Fact]
    public async Task ClosingTicketPersistsElapsedReactionAndResolutionMinutes()
    {
        await using var scope = await fixture.CreateScopeAsync();
        var db = scope.Db;
        var service = CreateService(scope);
        await service.UpdateAssignmentSettingAsync(new UpdateAssignmentSettingRequest { Mode = "manual" });
        var creator = await CreateUserAsync(db);
        var response = await service.CreateAsync(
            NewTicketRequest(),
            creator.Id,
            isStaff: false,
            isEngineer: false);

        await service.ChangeStatusAsync(
            response.Id,
            new ChangeTicketStatusRequest { StatusId = 2 },
            creator.Id,
            []);
        var ticket = await db.Tickets.SingleAsync(item => item.Id == response.Id);
        var reactionStartedAt = DateTimeOffset.UtcNow.AddMinutes(-60);
        ticket.SlaReactionStartedAt = reactionStartedAt;
        ticket.SlaReactionDeadline = DateTimeOffset.UtcNow.AddHours(1);
        ticket.SlaReactionAccumulatedPauseMinutes = 15;
        await db.SaveChangesAsync();

        var inProgress = await service.ChangeStatusAsync(
            response.Id,
            new ChangeTicketStatusRequest { StatusId = 3 },
            creator.Id,
            []);
        Assert.NotNull(inProgress!.ActualReactionTime);
        Assert.InRange(inProgress.SlaReactionElapsedMinutes!.Value, 44m, 46m);

        ticket = await db.Tickets.SingleAsync(item => item.Id == response.Id);
        ticket.SlaResolutionStartedAt = DateTimeOffset.UtcNow.AddMinutes(-60);
        ticket.SlaResolutionDeadline = DateTimeOffset.UtcNow.AddHours(1);
        ticket.SlaResolutionAccumulatedPauseMinutes = 15;
        db.TicketStatusTransitions.Add(new TicketStatusTransition
        {
            FromStatusId = 3,
            ToStatusId = 5
        });
        await db.SaveChangesAsync();

        var closed = await service.ChangeStatusAsync(
            response.Id,
            new ChangeTicketStatusRequest { StatusId = 5 },
            creator.Id,
            []);

        Assert.NotNull(closed!.ActualResolutionTime);
        Assert.InRange(closed.SlaResolutionElapsedMinutes!.Value, 44m, 46m);
    }

    [Fact]
    public async Task SlaDeadlineAutomaticallyEscalatesTicketOnlyOnce()
    {
        await using var scope = await fixture.CreateScopeAsync();
        var db = scope.Db;
        var service = CreateService(scope);
        await service.UpdateAssignmentSettingAsync(new UpdateAssignmentSettingRequest { Mode = "manual" });
        var creator = await CreateUserAsync(db);
        var head = await CreateUserAsync(db, "manager");
        var globalHead = await CreateUserAsync(db, "manager");
        var admin = await CreateUserAsync(db, "admin");
        await service.SetServiceDeskHeadAsync(new SetServiceDeskHeadRequest { UserId = globalHead.Id });
        await service.SetEscalationRuleAsync(
            1,
            new UpdateEscalationRuleRequest { OnSlaBreach = true, OnManual = true, IsActive = true, ManagerUserId = head.Id });
        var reactionResponse = await service.CreateAsync(
            NewTicketRequest(),
            creator.Id,
            isStaff: false,
            isEngineer: false);
        var resolutionResponse = await service.CreateAsync(
            NewTicketRequest() with { Priority = "Low" },
            creator.Id,
            isStaff: false,
            isEngineer: false);
        var maxResolutionResponse = await service.CreateAsync(
            NewTicketRequest(),
            creator.Id,
            isStaff: false,
            isEngineer: false);
        var disabledResponse = await service.CreateAsync(
            NewTicketRequest(typeId: 2),
            creator.Id,
            isStaff: false,
            isEngineer: false);
        await service.SetEscalationRuleAsync(
            2,
            new UpdateEscalationRuleRequest { OnSlaBreach = false, OnManual = true, IsActive = true });

        var tickets = await db.Tickets
            .Where(item => item.Id == reactionResponse.Id
                || item.Id == resolutionResponse.Id
                || item.Id == maxResolutionResponse.Id
                || item.Id == disabledResponse.Id)
            .ToDictionaryAsync(item => item.Id);
        var now = DateTimeOffset.UtcNow;
        var reactionTicket = tickets[reactionResponse.Id];
        reactionTicket.SlaReactionDeadline = now.AddMinutes(-1);
        var resolutionTicket = tickets[resolutionResponse.Id];
        resolutionTicket.ActualReactionTime = now.AddMinutes(-10);
        resolutionTicket.SlaResolutionStartedAt = now.AddMinutes(-60);
        resolutionTicket.SlaResolutionDeadline = now.AddMinutes(-1);
        var maxResolutionTicket = tickets[maxResolutionResponse.Id];
        maxResolutionTicket.ActualReactionTime = now.AddMinutes(-10);
        maxResolutionTicket.SlaResolutionStartedAt = now.AddMinutes(-60);
        maxResolutionTicket.SlaResolutionDeadline = now.AddMinutes(-1);
        var disabledTicket = tickets[disabledResponse.Id];
        disabledTicket.SlaReactionDeadline = now.AddMinutes(-1);
        await db.SaveChangesAsync();

        await service.ProcessSlaEscalationsAsync();
        await service.ProcessSlaEscalationsAsync();

        var escalations = await db.TicketEscalations.ToListAsync();
        Assert.Equal(2, escalations.Count);
        Assert.Contains(escalations, item => item.TicketId == resolutionTicket.Id && item.Reason == "OnSlaBreach:resolution");
        Assert.Contains(escalations, item => item.TicketId == maxResolutionTicket.Id && item.Reason == "OnSlaBreach:resolution");
        Assert.All(escalations, item => Assert.Null(item.InitiatorUserId));
        Assert.DoesNotContain(escalations, item => item.TicketId == reactionTicket.Id);
        Assert.DoesNotContain(escalations, item => item.TicketId == disabledTicket.Id);
        Assert.False(reactionTicket.IsReactionEscalated);
        Assert.True(resolutionTicket.IsResolutionEscalated);
        Assert.Equal("Средний", resolutionTicket.Priority);
        Assert.True(maxResolutionTicket.IsResolutionEscalated);

        var notifications = await db.Notifications
            .Where(item => item.TicketId == resolutionTicket.Id || item.TicketId == maxResolutionTicket.Id)
            .ToListAsync();
        Assert.Equal(3, notifications.Count);
        Assert.All(notifications, notification => Assert.Equal("TicketEscalated", notification.Type));
        Assert.Single(notifications, item => item.TicketId == resolutionTicket.Id && item.UserId == head.Id);
        Assert.DoesNotContain(notifications, item => item.TicketId == resolutionTicket.Id && item.UserId == admin.Id);
        Assert.DoesNotContain(notifications, item => item.TicketId == resolutionTicket.Id && item.UserId == globalHead.Id);
        Assert.Contains(notifications, item => item.TicketId == maxResolutionTicket.Id && item.UserId == head.Id);
        Assert.Contains(notifications, item => item.TicketId == maxResolutionTicket.Id && item.UserId == admin.Id);
        Assert.DoesNotContain(notifications, item => item.TicketId == maxResolutionTicket.Id && item.UserId == globalHead.Id);

        var resolutionEscalation = escalations.Single(item => item.TicketId == resolutionTicket.Id);
        Assert.Equal(new[] { head.Id }, JsonSerializer.Deserialize<int[]>(resolutionEscalation.NotifiedUserIds!));
        var maximumEscalation = escalations.Single(item => item.TicketId == maxResolutionTicket.Id);
        var rejection = new RejectEscalationRequest(maximumEscalation.Id, "Ошибка");
        await Assert.ThrowsAsync<InvalidOperationException>(() => service.RejectEscalationAsync(maxResolutionTicket.Id, rejection, head.Id));
        await Assert.ThrowsAsync<InvalidOperationException>(() => service.RejectEscalationAsync(maxResolutionTicket.Id, rejection, admin.Id, isAdmin: true));
        Assert.Equal(EscalationState.Pending, maximumEscalation.State);
        Assert.Equal(
            new[] { head.Id, admin.Id }.OrderBy(userId => userId),
            JsonSerializer.Deserialize<int[]>(maximumEscalation.NotifiedUserIds!)!.OrderBy(userId => userId));

        var history = await service.GetHistoryAsync(reactionTicket.Id, creator.Id, isStaff: false);
        Assert.DoesNotContain(history!, item => item.Event.Contains("эскалацию", StringComparison.OrdinalIgnoreCase));
        var resolutionHistory = await service.GetHistoryAsync(resolutionTicket.Id, creator.Id, isStaff: false);
        Assert.Contains(resolutionHistory!, item =>
            item.Event == "Система запустила эскалацию из-за нарушения SLA. Критичность повышена до Средний"
            && item.Actor == "Система");
        var maxResolutionHistory = await service.GetHistoryAsync(maxResolutionTicket.Id, creator.Id, isStaff: false);
        Assert.Contains(maxResolutionHistory!, item =>
            item.Event == "Система запустила эскалацию из-за нарушения SLA. Критичность осталась максимальной: Высокий"
            && item.Actor == "Система");
    }

    [Fact]
    public async Task CreateTicketUsesTenantWorkingScheduleWhenConfigured()
    {
        await using var scope = await fixture.CreateScopeAsync();
        var db = scope.Db;
        var service = CreateService(scope);
        await service.UpdateAssignmentSettingAsync(new UpdateAssignmentSettingRequest { Mode = "manual" });
        var tenant = await db.Tenants.SingleAsync(item => item.Id == 1);
        tenant.SlaMode = "working-hours";
        var schedule = new WorkingSchedule
        {
            TenantId = tenant.Id,
            Name = "Tenant business hours",
            ScheduleType = "work_hours",
            TimeZoneId = "UTC",
            IsActive = true
        };
        db.WorkingSchedules.Add(schedule);
        await db.SaveChangesAsync();
        db.WorkingHours.AddRange(Enumerable.Range(1, 5).Select(day => new WorkingHour
        {
            WorkingScheduleId = schedule.Id,
            DayOfWeek = day,
            StartTime = new TimeOnly(9, 0),
            EndTime = new TimeOnly(18, 0)
        }));
        await db.SaveChangesAsync();
        var creator = await CreateUserAsync(db);

        var response = await service.CreateAsync(
            NewTicketRequest(),
            creator.Id,
            isStaff: false,
            isEngineer: false);
        var ticket = await db.Tickets.SingleAsync(item => item.Id == response.Id);

        Assert.Equal("work_hours", SlaCalendarCalculator.Deserialize(ticket.SlaCalendarSnapshot!).ScheduleType);
        Assert.NotNull(ticket.SlaReactionDeadline);
        Assert.Null(ticket.SlaResolutionDeadline);
    }




    [Fact]
    public async Task CreateTicketByStaffRecordsSeparateRequester()
    {
        await using var scope = await fixture.CreateScopeAsync();
        var service = CreateService(scope);
        var agent = await CreateUserAsync(scope.Db, "agent");
        var requester = await CreateUserAsync(scope.Db);

        var ticket = await service.CreateAsync(
            NewTicketRequest(requesterId: requester.Id),
            agent.Id,
            isStaff: true,
            isEngineer: false);

        Assert.Equal(agent.Id, ticket.CreatorId);
        Assert.Equal(requester.Id, ticket.RequesterId);
        Assert.Equal(requester.FullName, ticket.RequesterName);
        Assert.True(await scope.Db.TicketAuditLogs.AnyAsync(log =>
            log.TicketId == ticket.Id && log.FieldName == "requesterId"));
    }

    [Fact]
    public async Task CreateTicketRejectsRequesterSelectionForPortalUser()
    {
        await using var scope = await fixture.CreateScopeAsync();
        var service = CreateService(scope);
        var portalUser = await CreateUserAsync(scope.Db);
        var otherUser = await CreateUserAsync(scope.Db);

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => service.CreateAsync(
            NewTicketRequest(requesterId: otherUser.Id),
            portalUser.Id,
            isStaff: false,
            isEngineer: false));
    }

    [Fact]
    public async Task RequesterCanReadOwnTicketCreatedByStaff()
    {
        await using var scope = await fixture.CreateScopeAsync();
        var service = CreateService(scope);
        var agent = await CreateUserAsync(scope.Db, "agent");
        var requester = await CreateUserAsync(scope.Db);
        var outsider = await CreateUserAsync(scope.Db);
        var ticket = await service.CreateAsync(
            NewTicketRequest(requesterId: requester.Id),
            agent.Id,
            isStaff: true,
            isEngineer: false);

        Assert.NotNull(await service.GetByIdAsync(ticket.Id, requester.Id, isStaff: false));
        Assert.NotNull(await service.GetHistoryAsync(ticket.Id, requester.Id, isStaff: false));
        Assert.NotNull(await service.GetMessagesAsync(ticket.Id, requester.Id, isStaff: false));
        Assert.Null(await service.GetByIdAsync(ticket.Id, outsider.Id, isStaff: false));
        Assert.Null(await service.GetMessagesAsync(ticket.Id, outsider.Id, isStaff: false));
    }

    [Fact]
    public async Task GetHistoryReturnsTicketAuditAndRestrictsOtherUsers()
    {
        await using var scope = await fixture.CreateScopeAsync();
        var service = CreateService(scope);
        var creator = await CreateUserAsync(scope.Db);
        var otherUser = await CreateUserAsync(scope.Db);
        var ticket = await service.CreateAsync(
            NewTicketRequest(),
            creator.Id,
            isStaff: false,
            isEngineer: false);

        var history = await service.GetHistoryAsync(ticket.Id, creator.Id, isStaff: false);
        var unauthorizedHistory = await service.GetHistoryAsync(ticket.Id, otherUser.Id, isStaff: false);

        var entry = Assert.Single(history!);
        Assert.Equal("Заявка создана", entry.Event);
        Assert.Equal(creator.FullName, entry.Actor);
        Assert.Null(unauthorizedHistory);
    }

    [Fact]
    public async Task TicketHistoryPagesReturnNewestChangesFirst()
    {
        await using var scope = await fixture.CreateScopeAsync();
        var service = CreateService(scope);
        var creator = await CreateUserAsync(scope.Db);
        var ticket = await CreateTicketAsync(scope.Db, creator.Id);
        var changedAt = DateTimeOffset.UtcNow;

        scope.Db.TicketAuditLogs.AddRange(
            new TicketAuditLog
            {
                TicketId = ticket.Id,
                UserId = creator.Id,
                FieldName = "priority",
                OldValue = "Низкий",
                NewValue = "Средний",
                ChangedAt = changedAt.AddMinutes(-2)
            },
            new TicketAuditLog
            {
                TicketId = ticket.Id,
                UserId = creator.Id,
                FieldName = "priority",
                OldValue = "Средний",
                NewValue = "Высокий",
                ChangedAt = changedAt.AddMinutes(-1)
            });
        await scope.Db.SaveChangesAsync();

        var newest = await service.GetHistoryAsync(ticket.Id, creator.Id, isStaff: false, skip: 0, take: 1);
        var older = await service.GetHistoryAsync(ticket.Id, creator.Id, isStaff: false, skip: 1, take: 1);

        Assert.Equal("Приоритет изменен: Средний → Высокий", Assert.Single(newest!).Event);
        Assert.Equal("Приоритет изменен: Низкий → Средний", Assert.Single(older!).Event);
    }

    [Fact]
    public async Task TicketRequestsAreRestrictedToTheCurrentTenant()
    {
        await using var scope = await fixture.CreateScopeAsync();
        var service = CreateService(scope);
        var tenantOneCreator = await CreateUserAsync(scope.Db);
        var tenantOneTicket = await service.CreateAsync(
            NewTicketRequest(),
            tenantOneCreator.Id,
            isStaff: false,
            isEngineer: false);

        await CreateTenantAsync(scope.Db, 2);
        scope.Db.ChangeTracker.Clear();
        scope.Db.SetTenantId(2);
        var tenantTwoType = new TicketType
        {
            TenantId = 2,
            Code = "incident",
            Name = "Incident",
            IsPortalAvailable = true
        };
        var tenantTwoStatus = new TicketStatus
        {
            TenantId = 2,
            Code = "new",
            Name = "New"
        };
        scope.Db.TicketTypes.Add(tenantTwoType);
        scope.Db.TicketStatuses.Add(tenantTwoStatus);
        await scope.Db.SaveChangesAsync();
        var tenantTwoCreator = await CreateUserAsync(scope.Db);
        var tenantTwoTicket = await service.CreateAsync(
            NewTicketRequest(typeId: tenantTwoType.Id),
            tenantTwoCreator.Id,
            isStaff: false,
            isEngineer: false);

        Assert.Equal(2, await scope.Db.Tickets
            .Where(ticket => ticket.Id == tenantTwoTicket.Id)
            .Select(ticket => ticket.TenantId)
            .SingleAsync());

        var secondContextOptions = new DbContextOptionsBuilder<ItsmDbContext>()
            .UseNpgsql(scope.Db.Database.GetConnectionString())
            .UseSnakeCaseNamingConvention()
            .Options;
        await using (var secondContext = new ItsmDbContext(secondContextOptions, new TenantContext()))
        {
            secondContext.SetTenantId(2);
            Assert.True(await secondContext.Tickets.AnyAsync(ticket => ticket.Id == tenantTwoTicket.Id));
            Assert.True(await secondContext.Users.AnyAsync(user => user.Id == tenantTwoCreator.Id));
            Assert.False(await secondContext.Users.AnyAsync(user => user.Id == tenantOneCreator.Id));
            secondContext.SetTenantId(1);
            Assert.False(await secondContext.Tickets.AnyAsync(ticket => ticket.Id == tenantTwoTicket.Id));
            Assert.True(await secondContext.Users.AnyAsync(user => user.Id == tenantOneCreator.Id));
            Assert.False(await secondContext.Users.AnyAsync(user => user.Id == tenantTwoCreator.Id));
        }

        scope.Db.ChangeTracker.Clear();
        scope.Db.SetTenantId(1);
        Assert.NotNull(await service.GetByIdAsync(tenantOneTicket.Id, tenantOneCreator.Id, isStaff: false));
        Assert.Null(await service.GetByIdAsync(tenantTwoTicket.Id, tenantOneCreator.Id, isStaff: true));
        Assert.Null(await service.UpdateAsync(
            tenantTwoTicket.Id,
            new UpdateTicketRequest { Priority = "Low" },
            tenantOneCreator.Id));
        Assert.Null(await service.GetMessagesAsync(tenantTwoTicket.Id, tenantOneCreator.Id, isStaff: true));
        Assert.Null(await service.AssignAsync(
            tenantTwoTicket.Id,
            new AssignTicketRequest { AssigneeId = tenantOneCreator.Id },
            tenantOneCreator.Id));
        Assert.Null(await service.EscalateAsync(tenantTwoTicket.Id, tenantOneCreator.Id));
        Assert.Single(await service.GetQueueAsync());
    }

    [Fact]
    public async Task ExpiredAttachmentCleanupOnlyRemovesCurrentTenantUploads()
    {
        await using var scope = await fixture.CreateScopeAsync();
        var service = CreateService(scope);
        var tenantOneCreator = await CreateUserAsync(scope.Db);
        var tenantOneTicket = await CreateTicketAsync(scope.Db, tenantOneCreator.Id);
        var tenantOneUploadId = await CreateExpiredUploadAsync(service, scope.Db, tenantOneTicket.Id, tenantOneCreator.Id);

        await CreateTenantAsync(scope.Db, 2);
        scope.Db.ChangeTracker.Clear();
        scope.Db.SetTenantId(2);
        var tenantTwoType = new TicketType
        {
            TenantId = 2,
            Code = "incident",
            Name = "Incident",
            IsPortalAvailable = true
        };
        var tenantTwoStatus = new TicketStatus
        {
            TenantId = 2,
            Code = "new",
            Name = "New"
        };
        scope.Db.TicketTypes.Add(tenantTwoType);
        scope.Db.TicketStatuses.Add(tenantTwoStatus);
        await scope.Db.SaveChangesAsync();
        var tenantTwoCreator = await CreateUserAsync(scope.Db);
        var tenantTwoTicket = await CreateTicketAsync(scope.Db, tenantTwoCreator.Id, typeId: tenantTwoType.Id, statusId: tenantTwoStatus.Id);
        var tenantTwoUploadId = await CreateExpiredUploadAsync(service, scope.Db, tenantTwoTicket.Id, tenantTwoCreator.Id);

        scope.Db.ChangeTracker.Clear();
        scope.Db.SetTenantId(1);
        var content = new MemoryStream(Encoding.UTF8.GetBytes("new upload"));
        await using (content)
            await service.UploadAttachmentAsync(
                tenantOneTicket.Id,
                tenantOneCreator.Id,
                isStaff: false,
                "new.txt",
                content,
                content.Length);

        Assert.False(await scope.Db.TicketAttachmentUploads.IgnoreQueryFilters()
            .AnyAsync(upload => upload.Id == tenantOneUploadId));
        Assert.True(await scope.Db.TicketAttachmentUploads.IgnoreQueryFilters()
            .AnyAsync(upload => upload.Id == tenantTwoUploadId));
    }

    [Fact]
    public async Task EngineerCanCreateRepairTicketForStockAndMoveAssetIntoRepair()
    {
        await using var scope = await fixture.CreateScopeAsync();
        var service = CreateService(scope);
        var creator = await CreateUserAsync(scope.Db);
        var asset = await CreateAssetAsync(scope.Db, AssetLifecycleStages.InStock);

        var ticket = await service.CreateAsync(
            NewTicketRequest(typeId: 5, assetId: asset.Id),
            creator.Id,
            isStaff: true,
            isEngineer: true);

        Assert.Equal(asset.Id, ticket.AssetId);
        Assert.Equal(AssetLifecycleStages.InRepair, (await scope.Db.Assets.FindAsync(asset.Id))!.LifecycleStage);
        Assert.Contains(await scope.Db.AssetHistoryLogs.Where(log => log.TicketId == ticket.Id).ToListAsync(),
            log => log.ActionType == AssetHistoryActionTypes.TicketCreated);
        Assert.Contains(await scope.Db.AssetHistoryLogs.Where(log => log.TicketId == ticket.Id).ToListAsync(),
            log => log.ActionType == AssetHistoryActionTypes.StageChanged
                && log.OldStatus == AssetLifecycleStages.InStock
                && log.NewStatus == AssetLifecycleStages.InRepair);
    }

    [Fact]
    public async Task PortalUserCannotCreateRepairRequestForAnyAsset()
    {
        await using var scope = await fixture.CreateScopeAsync();
        var service = CreateService(scope);
        var requester = await CreateUserAsync(scope.Db);
        var otherRequester = await CreateUserAsync(scope.Db);
        var assetClass = new AssetClass { Code = "laptop", Name = "Ноутбуки" };
        scope.Db.AssetClasses.Add(assetClass);
        await scope.Db.SaveChangesAsync();
        var asset = await CreateAssetAsync(scope.Db, AssetLifecycleStages.InUse);
        asset.AssignedUserId = requester.Id;
        asset.AssetClassId = assetClass.Id;
        var otherAsset = await CreateAssetAsync(scope.Db, AssetLifecycleStages.InUse);
        otherAsset.AssignedUserId = otherRequester.Id;
        otherAsset.AssetClassId = assetClass.Id;
        await scope.Db.SaveChangesAsync();

        var portalTypes = await service.GetPortalTicketTypesAsync();
        Assert.DoesNotContain(portalTypes, type => type.IsRepair);

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            service.CreateAsync(NewTicketRequest(typeId: 5, assetId: asset.Id),
                requester.Id,
                isStaff: false,
                isEngineer: false));

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => service.CreateAsync(
            NewTicketRequest(typeId: 5, assetId: otherAsset.Id),
            requester.Id,
            isStaff: false,
            isEngineer: false));
    }

    [Fact]
    public async Task RepairTicketCannotBeCreatedForAssetOutsideAllowedLifecycleStages()
    {
        await using var scope = await fixture.CreateScopeAsync();
        var service = CreateService(scope);
        var creator = await CreateUserAsync(scope.Db);
        var asset = await CreateAssetAsync(scope.Db, AssetLifecycleStages.Purchased);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.CreateAsync(NewTicketRequest(typeId: 5, assetId: asset.Id), creator.Id, isStaff: true, isEngineer: true));
        Assert.Empty(await scope.Db.Tickets.ToListAsync());
    }

    [Fact]
    public async Task RepairTicketClosureUpdatesAssetAndRecordsResolution()
    {
        await using var scope = await fixture.CreateScopeAsync();
        var service = CreateService(scope);
        var engineer = await CreateUserAsync(scope.Db, "agent");
        var asset = await CreateAssetAsync(scope.Db, AssetLifecycleStages.InStock);
        var ticket = await service.CreateAsync(
            NewTicketRequest(typeId: 5, assetId: asset.Id),
            engineer.Id,
            isStaff: true,
            isEngineer: true);

        var pendingStatus = await scope.Db.TicketStatuses.SingleAsync(status => status.Code == "pending");
        var inProgressStatus = await scope.Db.TicketStatuses.SingleAsync(status => status.Code == "in_progress");
        await service.ChangeStatusAsync(
            ticket.Id,
            new ChangeTicketStatusRequest { StatusId = pendingStatus.Id },
            engineer.Id,
            ["agent"]);
        await service.ChangeStatusAsync(
            ticket.Id,
            new ChangeTicketStatusRequest { StatusId = inProgressStatus.Id },
            engineer.Id,
            ["agent"]);
        scope.Db.TicketStatusTransitions.Add(new TicketStatusTransition
        {
            FromStatusId = inProgressStatus.Id,
            ToStatusId = 5
        });
        await scope.Db.SaveChangesAsync();

        await Assert.ThrowsAsync<ArgumentException>(() => service.ChangeStatusAsync(
            ticket.Id,
            new ChangeTicketStatusRequest { StatusId = 5 },
            engineer.Id,
            ["agent"]));

        await Assert.ThrowsAsync<ArgumentException>(() => service.ChangeStatusAsync(
            ticket.Id,
            new ChangeTicketStatusRequest
            {
                StatusId = 5,
                RepairResolution = "Заменен блок питания.",
                RepairOutcome = RepairOutcome.ReturnToExploitation
            },
            engineer.Id,
            ["agent"]));

        var employee = await CreateUserAsync(scope.Db);
        var closed = await service.ChangeStatusAsync(
            ticket.Id,
            new ChangeTicketStatusRequest
            {
                StatusId = 5,
                RepairResolution = "Заменен блок питания.",
                RepairOutcome = RepairOutcome.ReturnToExploitation,
                RepairToUserId = employee.Id
            },
            engineer.Id,
            ["agent"]);

        Assert.Equal("Закрыта", closed!.StatusName);
        var updatedAsset = (await scope.Db.Assets.FindAsync(asset.Id))!;
        Assert.Equal(AssetLifecycleStages.InUse, updatedAsset.LifecycleStage);
        Assert.Equal(employee.Id, updatedAsset.AssignedUserId);
        Assert.Null(updatedAsset.WarehouseId);
        Assert.NotNull(await scope.Db.Tickets.Where(item => item.Id == ticket.Id)
            .Select(item => item.ActualResolutionTime).SingleAsync());
        Assert.Contains(await scope.Db.TicketMessages.Where(message => message.TicketId == ticket.Id).ToListAsync(),
            message => message.MessageBody == "Заменен блок питания." && message.SourceType == "system");
    }

    [Fact]
    public async Task RepairTicketClosureToWarehouseRequiresAndStoresWarehouse()
    {
        await using var scope = await fixture.CreateScopeAsync();
        var service = CreateService(scope);
        var engineer = await CreateUserAsync(scope.Db, "agent");
        var asset = await CreateAssetAsync(scope.Db, AssetLifecycleStages.InUse);
        var ticket = await service.CreateAsync(
            NewTicketRequest(typeId: 5, assetId: asset.Id),
            engineer.Id,
            isStaff: true,
            isEngineer: true);

        scope.Db.TicketStatusTransitions.Add(new TicketStatusTransition
        {
            FromStatusId = ticket.StatusId,
            ToStatusId = 5
        });
        await scope.Db.SaveChangesAsync();

        var missingWarehouse = await Assert.ThrowsAsync<FieldValidationException>(() => service.ChangeStatusAsync(
            ticket.Id,
            new ChangeTicketStatusRequest
            {
                StatusId = 5,
                RepairResolution = "Ремонт завершен.",
                RepairOutcome = RepairOutcome.TransferToWarehouse
            },
            engineer.Id,
            ["agent"]));
        Assert.Equal(nameof(ChangeTicketStatusRequest.RepairToWarehouseCode), missingWarehouse.Field);

        var warehouseId = await CreateWarehouseAsync(scope.Db);
        var warehouseCode = await scope.Db.DictionaryValues
            .Where(value => value.Id == warehouseId)
            .Select(value => value.Code)
            .SingleAsync();
        await service.ChangeStatusAsync(
            ticket.Id,
            new ChangeTicketStatusRequest
            {
                StatusId = 5,
                RepairResolution = "Ремонт завершен.",
                RepairOutcome = RepairOutcome.TransferToWarehouse,
                RepairToWarehouseCode = warehouseCode
            },
            engineer.Id,
            ["agent"]);

        var updatedAsset = (await scope.Db.Assets.FindAsync(asset.Id))!;
        Assert.Equal(AssetLifecycleStages.InStock, updatedAsset.LifecycleStage);
        Assert.Equal(warehouseId, updatedAsset.WarehouseId);
        Assert.Null(updatedAsset.AssignedUserId);
    }

    [Fact]
    public async Task RepairTicketClosureReusesExistingAssigneeAndWarehouse()
    {
        await using var scope = await fixture.CreateScopeAsync();
        var service = CreateService(scope);
        var engineer = await CreateUserAsync(scope.Db, "agent");
        var inUseAsset = await CreateAssetAsync(scope.Db, AssetLifecycleStages.InUse);
        var existingAssigneeId = inUseAsset.AssignedUserId;
        var exploitationTicket = await service.CreateAsync(
            NewTicketRequest(typeId: 5, assetId: inUseAsset.Id),
            engineer.Id,
            isStaff: true,
            isEngineer: true);
        var inStockAsset = await CreateAssetAsync(scope.Db, AssetLifecycleStages.InStock);
        var existingWarehouseId = inStockAsset.WarehouseId;
        var warehouseTicket = await service.CreateAsync(
            NewTicketRequest(typeId: 5, assetId: inStockAsset.Id),
            engineer.Id,
            isStaff: true,
            isEngineer: true);

        scope.Db.TicketStatusTransitions.Add(new TicketStatusTransition
        {
            FromStatusId = exploitationTicket.StatusId,
            ToStatusId = 5
        });
        await scope.Db.SaveChangesAsync();

        await service.ChangeStatusAsync(
            exploitationTicket.Id,
            new ChangeTicketStatusRequest
            {
                StatusId = 5,
                RepairResolution = "Ремонт завершен.",
                RepairOutcome = RepairOutcome.ReturnToExploitation
            },
            engineer.Id,
            ["agent"]);
        await service.ChangeStatusAsync(
            warehouseTicket.Id,
            new ChangeTicketStatusRequest
            {
                StatusId = 5,
                RepairResolution = "Ремонт завершен.",
                RepairOutcome = RepairOutcome.TransferToWarehouse
            },
            engineer.Id,
            ["agent"]);

        var updatedInUseAsset = (await scope.Db.Assets.FindAsync(inUseAsset.Id))!;
        var updatedInStockAsset = (await scope.Db.Assets.FindAsync(inStockAsset.Id))!;
        Assert.Equal(AssetLifecycleStages.InUse, updatedInUseAsset.LifecycleStage);
        Assert.Equal(existingAssigneeId, updatedInUseAsset.AssignedUserId);
        Assert.Equal(AssetLifecycleStages.InStock, updatedInStockAsset.LifecycleStage);
        Assert.Equal(existingWarehouseId, updatedInStockAsset.WarehouseId);
    }

    [Fact]
    public async Task TicketVisibilityAndMessagesAreRestrictedToCreatorOrStaff()
    {
        await using var scope = await fixture.CreateScopeAsync();
        var service = CreateService(scope);
        var creator = await CreateUserAsync(scope.Db);
        var otherUser = await CreateUserAsync(scope.Db);
        var agent = await CreateUserAsync(scope.Db, "agent");
        var ticket = await CreateTicketAsync(scope.Db, creator.Id);

        scope.Db.TicketMessages.AddRange(
            new TicketMessage
            {
                TicketId = ticket.Id,
                AuthorId = creator.Id,
                MessageBody = "Public reply",
                IsInternal = false,
                CreatedAt = DateTimeOffset.UtcNow.AddMinutes(-1)
            },
            new TicketMessage
            {
                TicketId = ticket.Id,
                AuthorId = agent.Id,
                MessageBody = "Internal note",
                IsInternal = true,
                CreatedAt = DateTimeOffset.UtcNow
            });
        await scope.Db.SaveChangesAsync();

        Assert.Null(await service.GetByIdAsync(ticket.Id, otherUser.Id, isStaff: false));
        Assert.NotNull(await service.GetByIdAsync(ticket.Id, agent.Id, isStaff: true));
        Assert.Null(await service.GetMessagesAsync(ticket.Id, otherUser.Id, isStaff: false));
        Assert.Equal(
            new[] { "Public reply" },
            (await service.GetMessagesAsync(ticket.Id, creator.Id, isStaff: false))!.Select(message => message.MessageBody));
        Assert.Equal(
            2,
            (await service.GetMessagesAsync(ticket.Id, agent.Id, isStaff: true))!.Count);
        Assert.Equal(
            new[] { "Internal note" },
            (await service.GetMessagesAsync(ticket.Id, agent.Id, isStaff: true, skip: 0, take: 1))!.Select(message => message.MessageBody));
        Assert.Equal(
            new[] { "Public reply" },
            (await service.GetMessagesAsync(ticket.Id, creator.Id, isStaff: false, skip: 0, take: 1))!.Select(message => message.MessageBody));
    }

    [Fact]
    public async Task StatusTransitionRequiresConfiguredRoleAndWritesAudit()
    {
        await using var scope = await fixture.CreateScopeAsync();
        var service = CreateService(scope);
        var creator = await CreateUserAsync(scope.Db);
        var ticket = await CreateTicketAsync(scope.Db, creator.Id);
        var transition = await scope.Db.TicketStatusTransitions
            .SingleAsync(item => item.FromStatusId == 1 && item.ToStatusId == 2);
        transition.RequiredRoleCode = "agent";
        await scope.Db.SaveChangesAsync();

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            service.ChangeStatusAsync(
                ticket.Id,
                new ChangeTicketStatusRequest { StatusId = 2 },
                creator.Id,
                ["portal_user"]));

        var updated = await service.ChangeStatusAsync(
            ticket.Id,
            new ChangeTicketStatusRequest { StatusId = 2 },
            creator.Id,
            ["agent"]);

        Assert.Equal(2, updated!.StatusId);
        Assert.True(await scope.Db.TicketAuditLogs.AnyAsync(log =>
            log.TicketId == ticket.Id
            && log.FieldName == "statusId"
            && log.OldValue == "1"
            && log.NewValue == "2"));
    }

    [Fact]
    public async Task PortalRequesterCanCloseOwnReviewedTicketAndTransitionIsAudited()
    {
        await using var scope = await fixture.CreateScopeAsync();
        var service = CreateService(scope);
        var requester = await CreateUserAsync(scope.Db);
        var reviewStatusId = await scope.Db.TicketStatuses
            .Where(status => status.Code == "review")
            .Select(status => status.Id)
            .SingleAsync();
        var closedStatusId = await scope.Db.TicketStatuses
            .Where(status => status.Code == "closed")
            .Select(status => status.Id)
            .SingleAsync();
        var ticket = await CreateTicketAsync(scope.Db, requester.Id, statusId: reviewStatusId);

        var updated = await service.ReviewPortalTicketAsync(
            ticket.Id,
            new ReviewPortalTicketRequest { Accepted = true },
            requester.Id);

        Assert.Equal("Закрыта", updated!.StatusName);
        Assert.True(await scope.Db.TicketAuditLogs.AnyAsync(log =>
            log.TicketId == ticket.Id
            && log.FieldName == "statusId"
            && log.OldValue == reviewStatusId.ToString()
            && log.NewValue == closedStatusId.ToString()));
    }

    [Fact]
    public async Task PortalRequesterCanReturnOwnReviewedTicketWithPublicComment()
    {
        await using var scope = await fixture.CreateScopeAsync();
        var service = CreateService(scope);
        var requester = await CreateUserAsync(scope.Db);
        var reviewStatusId = await scope.Db.TicketStatuses
            .Where(status => status.Code == "review")
            .Select(status => status.Id)
            .SingleAsync();
        var ticket = await CreateTicketAsync(scope.Db, requester.Id, statusId: reviewStatusId);

        var updated = await service.ReviewPortalTicketAsync(
            ticket.Id,
            new ReviewPortalTicketRequest { Accepted = false, Comment = "Нужно исправить." },
            requester.Id);

        Assert.Equal("Ожидает выполнения", updated!.StatusName);
        var comment = await scope.Db.TicketMessages.SingleAsync(message => message.TicketId == ticket.Id);
        Assert.Equal("Нужно исправить.", comment.MessageBody);
        Assert.False(comment.IsInternal);
    }

    [Fact]
    public async Task PortalRequesterCannotReviewAnotherUsersTicket()
    {
        await using var scope = await fixture.CreateScopeAsync();
        var service = CreateService(scope);
        var requester = await CreateUserAsync(scope.Db);
        var otherUser = await CreateUserAsync(scope.Db);
        var reviewStatusId = await scope.Db.TicketStatuses
            .Where(status => status.Code == "review")
            .Select(status => status.Id)
            .SingleAsync();
        var ticket = await CreateTicketAsync(scope.Db, requester.Id, statusId: reviewStatusId);

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            service.ReviewPortalTicketAsync(
                ticket.Id,
                new ReviewPortalTicketRequest { Accepted = true },
                otherUser.Id));
        Assert.Equal(reviewStatusId, (await scope.Db.Tickets.SingleAsync(item => item.Id == ticket.Id)).StatusId);
    }

    [Fact]
    public async Task ManualAssignmentAcceptsActiveEngineersAndManagers()
    {
        await using var scope = await fixture.CreateScopeAsync();
        var service = CreateService(scope);
        var creator = await CreateUserAsync(scope.Db, "manager");
        var engineer = await CreateUserAsync(scope.Db, "agent");
        var manager = await CreateUserAsync(scope.Db, "manager");
        var inactiveManager = await CreateUserAsync(scope.Db, "manager", isActive: false);
        var portalUser = await CreateUserAsync(scope.Db);
        var ticket = await CreateTicketAsync(scope.Db, creator.Id);

        var lookups = await service.GetLookupsAsync();
        Assert.Contains(lookups.Assignees, assignee => assignee.Id == engineer.Id);
        Assert.Contains(lookups.Assignees, assignee => assignee.Id == manager.Id);
        Assert.DoesNotContain(lookups.Assignees, assignee => assignee.Id == inactiveManager.Id || assignee.Id == portalUser.Id);

        await Assert.ThrowsAsync<ArgumentException>(() =>
            service.AssignAsync(ticket.Id, new AssignTicketRequest { AssigneeId = portalUser.Id }, creator.Id));
        await Assert.ThrowsAsync<ArgumentException>(() =>
            service.AssignAsync(ticket.Id, new AssignTicketRequest { AssigneeId = inactiveManager.Id }, creator.Id));

        var assigned = await service.AssignAsync(
            ticket.Id,
            new AssignTicketRequest { AssigneeId = engineer.Id },
            creator.Id);

        Assert.Equal(engineer.Id, assigned!.AssigneeId);
        Assert.Equal(engineer.FullName, assigned.AssigneeName);

        var reassigned = await service.AssignAsync(
            ticket.Id,
            new AssignTicketRequest { AssigneeId = manager.Id },
            creator.Id);

        Assert.Equal(manager.Id, reassigned!.AssigneeId);
        Assert.Equal(manager.FullName, reassigned.AssigneeName);
        Assert.True(await scope.Db.TicketAuditLogs.AnyAsync(log =>
            log.TicketId == ticket.Id && log.FieldName == "assigneeId"));
    }

    [Fact]
    public async Task UpdatePersistsPriorityCustomFieldsAndAssigneeRemoval()
    {
        await using var scope = await fixture.CreateScopeAsync();
        var service = CreateService(scope);
        var creator = await CreateUserAsync(scope.Db, "manager");
        var engineer = await CreateUserAsync(scope.Db, "agent");
        var ticket = await CreateTicketAsync(scope.Db, creator.Id);
        await service.AssignAsync(ticket.Id, new AssignTicketRequest { AssigneeId = engineer.Id }, creator.Id);

        var updated = await service.UpdateAsync(
            ticket.Id,
            new UpdateTicketRequest
            {
                Priority = "  Critical ",
                AssigneeId = JsonDocument.Parse("null").RootElement.Clone(),
                CustomFieldsData = JsonDocument.Parse("{\"impact\":\"department\"}").RootElement.Clone()
            },
            creator.Id);

        Assert.Equal("Critical", updated!.Priority);
        Assert.Null(updated.AssigneeId);
        Assert.Equal("department", updated.CustomFieldsData!.Value.GetProperty("impact").GetString());
        Assert.True(await scope.Db.TicketAuditLogs.AnyAsync(log =>
            log.TicketId == ticket.Id && log.FieldName == "priority"));
        Assert.True(await scope.Db.TicketAuditLogs.AnyAsync(log =>
            log.TicketId == ticket.Id && log.FieldName == "assigneeId"));
        Assert.True(await scope.Db.TicketAuditLogs.AnyAsync(log =>
            log.TicketId == ticket.Id && log.FieldName == "customFieldsData"));
    }

    [Fact]
    public async Task QueueReturnsNewestTicketsFirst()
    {
        await using var scope = await fixture.CreateScopeAsync();
        var service = CreateService(scope);
        var creator = await CreateUserAsync(scope.Db);
        var older = await CreateTicketAsync(scope.Db, creator.Id);
        older.CreatedAt = DateTimeOffset.UtcNow.AddMinutes(-5);
        await scope.Db.SaveChangesAsync();
        var newer = await CreateTicketAsync(scope.Db, creator.Id);

        var queue = await service.GetQueueAsync();
        var ticketIds = queue.Select(item => item.Id).ToList();

        Assert.True(ticketIds.IndexOf(newer.Id) < ticketIds.IndexOf(older.Id));
    }

    [Fact]
    public async Task AttachmentUploadCanOnlyBeConsumedOnceByItsUploaderForItsTicket()
    {
        await using var scope = await fixture.CreateScopeAsync();
        var service = CreateService(scope);
        var creator = await CreateUserAsync(scope.Db);
        var otherUser = await CreateUserAsync(scope.Db);
        var ticket = await CreateTicketAsync(scope.Db, creator.Id);
        var data = Encoding.UTF8.GetBytes("diagnostic details");
        await using var uploadStream = new MemoryStream(data);
        var upload = await service.UploadAttachmentAsync(
            ticket.Id,
            creator.Id,
            isStaff: false,
            @"C:\client\diagnostics.txt",
            uploadStream,
            data.Length);

        Assert.NotNull(upload);
        var request = new CreateTicketMessageRequest
        {
            MessageBody = "Прикладываю журнал диагностики.",
            Attachments = [upload!.Id]
        };
        var message = await service.CreateMessageAsync(ticket.Id, request, creator.Id, isStaff: false);

        var attachment = Assert.Single(message!.Attachments);
        Assert.Equal("diagnostics.txt", attachment.FileName);
        var file = await service.OpenAttachmentAsync(ticket.Id, attachment.Id, creator.Id, isStaff: false);
        Assert.NotNull(file);
        await using (file!.Content)
        using (var output = new MemoryStream())
        {
            await file.Content.CopyToAsync(output);
            Assert.Equal(data, output.ToArray());
        }

        Assert.Null(await service.OpenAttachmentAsync(ticket.Id, attachment.Id, otherUser.Id, isStaff: false));
        await Assert.ThrowsAsync<ArgumentException>(() =>
            service.CreateMessageAsync(ticket.Id, request, creator.Id, isStaff: false));
    }

    [Fact]
    public async Task PortalUserCannotCreateInternalMessagesOrAttachAnotherUsersUpload()
    {
        await using var scope = await fixture.CreateScopeAsync();
        var service = CreateService(scope);
        var creator = await CreateUserAsync(scope.Db);
        var otherUser = await CreateUserAsync(scope.Db);
        var ticket = await CreateTicketAsync(scope.Db, creator.Id);

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            service.CreateMessageAsync(
                ticket.Id,
                new CreateTicketMessageRequest { MessageBody = "Internal", IsInternal = true },
                creator.Id,
                isStaff: false));

        var bytes = Encoding.UTF8.GetBytes("another user's file");
        await using var content = new MemoryStream(bytes);
        var upload = await service.UploadAttachmentAsync(
            ticket.Id,
            otherUser.Id,
            isStaff: true,
            "other.txt",
            content,
            bytes.Length);

        await Assert.ThrowsAsync<ArgumentException>(() =>
            service.CreateMessageAsync(
                ticket.Id,
                new CreateTicketMessageRequest { MessageBody = "Trying to attach", Attachments = [upload!.Id] },
                creator.Id,
                isStaff: false));
    }

    [Fact]
    public async Task ManualEscalationRaisesCriticalityAndNotifiesConfiguredHeadAndAdmins()
    {
        await using var scope = await fixture.CreateScopeAsync();
        var service = CreateService(scope);
        var creator = await CreateUserAsync(scope.Db);
        var head = await CreateUserAsync(scope.Db, "manager");
        var globalHead = await CreateUserAsync(scope.Db, "manager");
        var admin = await CreateUserAsync(scope.Db, "admin");
        var ticket = await CreateTicketAsync(scope.Db, creator.Id, criticalityLevelId: 1);
        await service.SetServiceDeskHeadAsync(new SetServiceDeskHeadRequest { UserId = globalHead.Id });
        await service.SetEscalationRuleAsync(
            ticket.TypeId,
            new UpdateEscalationRuleRequest { OnSlaBreach = true, OnManual = true, IsActive = true, ManagerUserId = head.Id });

        var escalation = await service.EscalateAsync(ticket.Id, creator.Id);

        Assert.Equal("OnManual", escalation!.Reason);
        Assert.Equal(1, escalation.FromCriticalityLevelId);
        Assert.Equal(2, escalation.ToCriticalityLevelId);
        Assert.Equal("Средний", (await scope.Db.Tickets.AsNoTracking().SingleAsync(item => item.Id == ticket.Id)).Priority);
        Assert.Equal(new[] { head.Id }, escalation.NotifiedUserIds);
        Assert.Equal(new[] { head.Id }, await scope.Db.Notifications
            .Where(notification => notification.TicketId == ticket.Id)
            .Select(notification => notification.UserId)
            .ToArrayAsync());
        var storedRecipientIds = await scope.Db.TicketEscalations
            .Where(item => item.TicketId == ticket.Id)
            .Select(item => item.NotifiedUserIds)
            .SingleAsync();
        Assert.Equal(new[] { head.Id }, JsonSerializer.Deserialize<int[]>(storedRecipientIds!)!);
        Assert.DoesNotContain(admin.Id, escalation.NotifiedUserIds);
        Assert.DoesNotContain(globalHead.Id, escalation.NotifiedUserIds);
        Assert.Equal(2, (await scope.Db.Tickets.FindAsync(ticket.Id))!.CriticalityLevelId);
        var view = await service.GetByIdAsync(ticket.Id, creator.Id, isStaff: false);
        Assert.Equal("Открыта", view!.StatusName);
        Assert.Equal("Pending", view.EscalationState);
        var history = await service.GetHistoryAsync(ticket.Id, creator.Id, isStaff: false);
        Assert.Contains(history!, item =>
            item.Event == "Ручная эскалация запущена"
            && item.Actor == creator.FullName);
    }

    [Fact]
    public async Task DefaultManagerAppliesOnlyToConfiguredRules()
    {
        await using var scope = await fixture.CreateScopeAsync();
        var service = CreateService(scope);
        var creator = await CreateUserAsync(scope.Db);
        var head = await CreateUserAsync(scope.Db, "manager");
        var ticket = await CreateTicketAsync(scope.Db, creator.Id, criticalityLevelId: 1);
        await service.SetServiceDeskHeadAsync(new SetServiceDeskHeadRequest { UserId = head.Id });

        await Assert.ThrowsAsync<InvalidOperationException>(() => service.EscalateAsync(ticket.Id, creator.Id));

        Assert.Empty(await scope.Db.TicketEscalations.ToListAsync());
        Assert.Empty(await scope.Db.Notifications.Where(notification => notification.TicketId == ticket.Id).ToListAsync());
        await service.SetEscalationRuleAsync(ticket.TypeId, new UpdateEscalationRuleRequest
        {
            IsActive = true, OnManual = true, OnSlaBreach = true, ManagerUserId = null
        });
        var result = await service.EscalateAsync(ticket.Id, creator.Id);
        Assert.Equal(head.Id, Assert.Single(result!.NotifiedUserIds));
        Assert.Equal(head.Id, Assert.Single((await service.GetPendingEscalationsAsync())!).ManagerUserId);
        await service.AcceptEscalationAsync(ticket.Id, new AcceptEscalationRequest(), head.Id, false);
    }

    [Fact]
    public async Task ManualEscalationAtMaximumCriticalityNotifiesConfiguredHeadAndAdmins()
    {
        await using var scope = await fixture.CreateScopeAsync();
        var service = CreateService(scope);
        var creator = await CreateUserAsync(scope.Db);
        var head = await CreateUserAsync(scope.Db, "manager");
        var globalHead = await CreateUserAsync(scope.Db, "manager");
        var admin = await CreateUserAsync(scope.Db, "admin");
        var maximumCriticalityId = await scope.Db.CriticalityLevels
            .Where(level => level.IsActive)
            .OrderByDescending(level => level.SortOrder)
            .ThenByDescending(level => level.Id)
            .Select(level => level.Id)
            .FirstAsync();
        var ticket = await CreateTicketAsync(scope.Db, creator.Id, criticalityLevelId: maximumCriticalityId);
        await service.SetServiceDeskHeadAsync(new SetServiceDeskHeadRequest { UserId = globalHead.Id });
        await ConfigureEscalationRuleAsync(service, ticket.TypeId, head.Id);

        var escalation = await service.EscalateAsync(ticket.Id, creator.Id);

        Assert.Equal(maximumCriticalityId, escalation!.FromCriticalityLevelId);
        Assert.Null(escalation.ToCriticalityLevelId);
        Assert.Equal(new[] { head.Id, admin.Id }.OrderBy(userId => userId), escalation.NotifiedUserIds);
        Assert.Equal(new[] { head.Id, admin.Id }.OrderBy(userId => userId), await scope.Db.Notifications
            .Where(notification => notification.TicketId == ticket.Id)
            .Select(notification => notification.UserId)
            .OrderBy(userId => userId)
            .ToArrayAsync());
        Assert.DoesNotContain(globalHead.Id, escalation.NotifiedUserIds);
    }

    [Theory]
    [InlineData(false, "missing")]
    [InlineData(false, "inactive")]
    [InlineData(false, "not-engineer")]
    [InlineData(true, "missing")]
    [InlineData(true, "inactive")]
    [InlineData(true, "not-engineer")]
    public async Task EscalationFailsWhenConfiguredHeadIsMissingInactiveOrNotAnEngineer(
        bool automatic,
        string headState)
    {
        await using var scope = await fixture.CreateScopeAsync();
        var db = scope.Db;
        var service = CreateService(scope);
        var creator = await CreateUserAsync(db);
        var globalHead = await CreateUserAsync(db, "manager");
        var head = headState == "missing" ? null : await CreateUserAsync(db, "manager");
        var ticket = await CreateTicketAsync(db, creator.Id, criticalityLevelId: 1);
        if (head != null)
            await service.SetServiceDeskHeadAsync(new SetServiceDeskHeadRequest { UserId = globalHead.Id });
        await SetEscalationRuleDirectlyAsync(db, ticket.TypeId, head?.Id);

        if (headState == "inactive")
        {
            head!.IsActive = false;
            await db.SaveChangesAsync();
        }
        else if (headState == "not-engineer")
        {
            var configuredHead = head!;
            var adminRoleId = await db.SystemRoles
                .Where(role => role.Code == "admin")
                .Select(role => role.Id)
                .SingleAsync();
            var mapping = await db.UserRoleMappings.SingleAsync(item => item.UserId == configuredHead.Id);
            db.UserRoleMappings.Remove(mapping);
            await db.SaveChangesAsync();
            db.UserRoleMappings.Add(new UserRoleMapping { UserId = configuredHead.Id, RoleId = adminRoleId });
            await db.SaveChangesAsync();
        }

        if (automatic)
        {
            ticket.ActualReactionTime = DateTimeOffset.UtcNow.AddMinutes(-10);
            ticket.SlaResolutionDeadline = DateTimeOffset.UtcNow.AddMinutes(-1);
            await db.SaveChangesAsync();
        }

        InvalidOperationException exception;
        if (automatic)
        {
            exception = await Assert.ThrowsAsync<InvalidOperationException>(() => service.ProcessSlaEscalationsAsync());
        }
        else
        {
            exception = await Assert.ThrowsAsync<InvalidOperationException>(() => service.EscalateAsync(ticket.Id, creator.Id));
        }

        Assert.Contains("Конфигурационная ошибка", exception.Message);
        Assert.Empty(await db.TicketEscalations.Where(item => item.TicketId == ticket.Id).ToListAsync());
        Assert.Empty(await db.Notifications.Where(item => item.TicketId == ticket.Id).ToListAsync());
        Assert.Equal(1, (await db.Tickets.SingleAsync(item => item.Id == ticket.Id)).CriticalityLevelId);
    }


    [Fact]
    public async Task LegacyEscalationMigrationRestoresStageAndOnlyLatestPendingDecision()
    {
        await using var scope = await fixture.CreateScopeAsync();
        var db = scope.Db;
        var creator = await CreateUserAsync(db);
        var ticket = await CreateTicketAsync(db, creator.Id, criticalityLevelId: 2, statusId: 6);
        var first = new TicketEscalation { TicketId = ticket.Id, Reason = "OnManual", State = EscalationState.Rejected };
        db.TicketEscalations.Add(first);
        await db.SaveChangesAsync();
        db.TicketAuditLogs.Add(new TicketAuditLog
        {
            TicketId = ticket.Id, FieldName = "escalationRejected", OldValue = first.Id.ToString(), NewValue = "Ошибка"
        });
        db.TicketAuditLogs.Add(new TicketAuditLog
        {
            TicketId = ticket.Id, FieldName = "statusId", OldValue = "3", NewValue = "6"
        });
        db.TicketEscalations.Add(new TicketEscalation { TicketId = ticket.Id, Reason = "OnManual" });
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        await db.Database.MigrateAsync("20261218003631_AddOperationalQueueIndexes");
        await db.Database.MigrateAsync();

        var restored = await db.Tickets.SingleAsync(item => item.Id == ticket.Id);
        Assert.Equal(3, restored.StatusId);
        Assert.Equal("Средний", restored.Priority);
        var states = await db.TicketEscalations.Where(item => item.TicketId == ticket.Id)
            .OrderBy(item => item.Id).Select(item => item.State).ToArrayAsync();
        Assert.Equal(new[] { EscalationState.Rejected, EscalationState.Pending }, states);
    }

    [Fact]
    public async Task MaximumEscalationCanBeControlledByAdminAndCompletesOnClosure()
    {
        await using var scope = await fixture.CreateScopeAsync();
        var service = CreateService(scope);
        var creator = await CreateUserAsync(scope.Db);
        var manager = await CreateUserAsync(scope.Db, "manager");
        var admin = await CreateUserAsync(scope.Db, "admin");
        var agent = await CreateUserAsync(scope.Db, "agent");
        var ticket = await CreateTicketAsync(scope.Db, creator.Id, criticalityLevelId: 2, statusId: 3);
        await ConfigureEscalationRuleAsync(service, ticket.TypeId, manager.Id);
        var escalation = await service.EscalateAsync(ticket.Id, creator.Id);
        await service.ChangeStatusAsync(ticket.Id, new ChangeTicketStatusRequest { StatusId = 4 }, agent.Id, ["agent"]);
        var pending = Assert.Single((await service.GetPendingEscalationsAsync())!);
        Assert.True(pending.IsMaximumCriticality);
        Assert.Equal(4, pending.StatusId);
        await service.AcceptEscalationAsync(ticket.Id,
            new AcceptEscalationRequest { EscalationId = escalation!.Id, AssigneeId = agent.Id }, admin.Id, true);
        Assert.Equal(agent.Id, ticket.AssigneeId);
        Assert.Equal(4, ticket.StatusId);
        var closed = await service.ChangeStatusAsync(ticket.Id, new ChangeTicketStatusRequest { StatusId = 5 }, creator.Id, ["portal_user"]);
        Assert.Equal("Completed", closed!.EscalationState);
    }

    [Fact]
    public async Task RejectionRestoresTicketAndKeepsReadableHistoryAcrossEscalations()
    {
        await using var scope = await fixture.CreateScopeAsync();
        var service = CreateService(scope);
        var creator = await CreateUserAsync(scope.Db);
        var head = await CreateUserAsync(scope.Db, "manager");
        var other = await CreateUserAsync(scope.Db, "manager");
        var ticket = await CreateTicketAsync(scope.Db, creator.Id, criticalityLevelId: 1);
        var status = ticket.StatusId;
        await ConfigureEscalationRuleAsync(service, ticket.TypeId, head.Id);
        var first = await service.EscalateAsync(ticket.Id, creator.Id);
        var request = new RejectEscalationRequest(first!.Id, "Уже решается");
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => service.RejectEscalationAsync(ticket.Id, request, other.Id));
        await Assert.ThrowsAsync<InvalidOperationException>(() => service.RejectEscalationAsync(ticket.Id, request with { Reason = " " }, head.Id));
        Assert.True(await service.RejectEscalationAsync(ticket.Id, request, head.Id));
        Assert.Equal(status, ticket.StatusId);
        Assert.Equal("Низкий", ticket.Priority);
        Assert.Empty((await service.GetPendingEscalationsAsync())!);
        var history = await service.GetHistoryAsync(ticket.Id, creator.Id, false);
        Assert.Contains(history!, item => item.Event.Contains("Эскалация отклонена. Причина: Уже решается"));
        Assert.Contains(history!, item => item.Event.Contains("Средний → Низкий"));
        Assert.DoesNotContain(history!, item => item.Event.Contains("Статус изменен"));
        var second = await service.EscalateAsync(ticket.Id, creator.Id);
        Assert.Equal(second!.Id, Assert.Single((await service.GetPendingEscalationsAsync())!).EscalationId);
        await Assert.ThrowsAsync<InvalidOperationException>(() => service.RejectEscalationAsync(ticket.Id, request, head.Id));
    }

    [Fact]
    public async Task EscalatedTicketIsListedAsPendingUntilAccepted()
    {
        await using var scope = await fixture.CreateScopeAsync();
        var service = CreateService(scope);
        var creator = await CreateUserAsync(scope.Db);
        var head = await CreateUserAsync(scope.Db, "manager");
        var ticket = await CreateTicketAsync(scope.Db, creator.Id, criticalityLevelId: 1);

        await ConfigureEscalationRuleAsync(service, ticket.TypeId, head.Id);

        await service.EscalateAsync(ticket.Id, creator.Id);

        var pending = await service.GetPendingEscalationsAsync();
        var item = Assert.Single(pending!);
        Assert.Equal(ticket.Id, item.TicketId);
        Assert.Null(item.AcceptedByUserId);
        Assert.Equal("Открыта", item.StatusName);
    }

    [Fact]
    public async Task ManagerControlsEscalationWithoutChangingWorkflow()
    {
        await using var scope = await fixture.CreateScopeAsync();
        var service = CreateService(scope);
        var creator = await CreateUserAsync(scope.Db);
        var head = await CreateUserAsync(scope.Db, "manager");
        var ticket = await CreateTicketAsync(scope.Db, creator.Id, criticalityLevelId: 1);

        await ConfigureEscalationRuleAsync(service, ticket.TypeId, head.Id);
        await service.EscalateAsync(ticket.Id, creator.Id);

        var accepted = await service.AcceptEscalationAsync(
            ticket.Id,
            new AcceptEscalationRequest { Comment = "Беру в работу" },
            head.Id,
            isAdmin: false);

        Assert.NotNull(accepted);
        Assert.Equal(head.Id, accepted!.AcceptedByUserId);
        Assert.Equal("Беру в работу", accepted.Comment);

        var updated = await service.GetByIdAsync(ticket.Id, head.Id, isStaff: true);
        Assert.Equal("Открыта", updated!.StatusName);
        Assert.Equal("Controlled", updated.EscalationState);
        Assert.Null(updated.AssigneeId);

        Assert.Empty((await service.GetPendingEscalationsAsync())!);
        Assert.True(await scope.Db.Notifications.AnyAsync(notification =>
            notification.UserId == creator.Id && notification.Type == "TicketEscalationAccepted"));
        Assert.True(await scope.Db.TicketAuditLogs.AnyAsync(log =>
            log.TicketId == ticket.Id && log.FieldName == "escalationAccepted"));
        var history = await service.GetHistoryAsync(ticket.Id, head.Id, isStaff: true);
        Assert.Contains(history!, item =>
            item.Event == "Эскалация принята под контроль"
            && item.Actor == head.FullName);
    }

    [Fact]
    public async Task EscalationCannotBeAcceptedTwice()
    {
        await using var scope = await fixture.CreateScopeAsync();
        var service = CreateService(scope);
        var creator = await CreateUserAsync(scope.Db);
        var head = await CreateUserAsync(scope.Db, "manager");
        var ticket = await CreateTicketAsync(scope.Db, creator.Id, criticalityLevelId: 1);

        await ConfigureEscalationRuleAsync(service, ticket.TypeId, head.Id);
        await service.EscalateAsync(ticket.Id, creator.Id);
        await service.AcceptEscalationAsync(ticket.Id, new AcceptEscalationRequest(), head.Id, isAdmin: false);

        await Assert.ThrowsAsync<InvalidOperationException>(() => service.AcceptEscalationAsync(
            ticket.Id,
            new AcceptEscalationRequest(),
            head.Id,
            isAdmin: false));
    }

    [Fact]
    public async Task EscalationCanOnlyBeAcceptedByHeadOrAdmin()
    {
        await using var scope = await fixture.CreateScopeAsync();
        var service = CreateService(scope);
        var creator = await CreateUserAsync(scope.Db);
        var head = await CreateUserAsync(scope.Db, "manager");
        var otherAgent = await CreateUserAsync(scope.Db, "agent");
        var ticket = await CreateTicketAsync(scope.Db, creator.Id, criticalityLevelId: 1);

        await ConfigureEscalationRuleAsync(service, ticket.TypeId, head.Id);
        await service.EscalateAsync(ticket.Id, creator.Id);

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => service.AcceptEscalationAsync(
            ticket.Id,
            new AcceptEscalationRequest(),
            otherAgent.Id,
            isAdmin: false));

        Assert.Single((await service.GetPendingEscalationsAsync())!);
    }

    [Fact]
    public async Task AdminCannotInterveneBelowMaximum()
    {
        await using var scope = await fixture.CreateScopeAsync();
        var service = CreateService(scope);
        var creator = await CreateUserAsync(scope.Db);
        var head = await CreateUserAsync(scope.Db, "manager");
        var admin = await CreateUserAsync(scope.Db, "admin");
        var ticket = await CreateTicketAsync(scope.Db, creator.Id, criticalityLevelId: 1);

        await ConfigureEscalationRuleAsync(service, ticket.TypeId, head.Id);
        await service.EscalateAsync(ticket.Id, creator.Id);

        var pending = Assert.Single((await service.GetPendingEscalationsAsync())!);
        Assert.False(pending.IsMaximumCriticality);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => service.RejectEscalationAsync(
            ticket.Id, new RejectEscalationRequest(pending.EscalationId, "Ошибка"), admin.Id, isAdmin: true));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => service.AcceptEscalationAsync(
            ticket.Id,
            new AcceptEscalationRequest(),
            admin.Id,
            isAdmin: true));
    }

    [Fact]
    public async Task ClosedTicketEscalationIsRejected()
    {
        await using var scope = await fixture.CreateScopeAsync();
        var service = CreateService(scope);
        var creator = await CreateUserAsync(scope.Db);
        var head = await CreateUserAsync(scope.Db, "manager");
        var ticket = await CreateTicketAsync(scope.Db, creator.Id, statusId: 5);
        await service.SetServiceDeskHeadAsync(new SetServiceDeskHeadRequest { UserId = head.Id });

        await Assert.ThrowsAsync<InvalidOperationException>(() => service.EscalateAsync(ticket.Id, creator.Id));
        Assert.Empty(await scope.Db.TicketEscalations.ToListAsync());
    }

    [Fact]
    public async Task AutoAssignmentRespectsSpecializationGroup()
    {
        await using var scope = await fixture.CreateScopeAsync();
        var service = CreateService(scope);
        await service.UpdateAssignmentSettingAsync(new UpdateAssignmentSettingRequest { Mode = "auto" });
        var creator = await CreateUserAsync(scope.Db);
        var groupOneAgent = await CreateUserAsync(scope.Db, "agent");
        var groupTwoAgent = await CreateUserAsync(scope.Db, "agent");

        var groupOne = new AgentGroup { TenantId = scope.Db.GetCurrentTenantId(), Code = "network", Name = "Сеть" };
        var groupTwo = new AgentGroup { TenantId = scope.Db.GetCurrentTenantId(), Code = "office", Name = "Офис" };
        scope.Db.AgentGroups.AddRange(groupOne, groupTwo);
        await scope.Db.SaveChangesAsync();
        scope.Db.AgentGroupMembers.AddRange(
            new AgentGroupMember { AgentGroupId = groupOne.Id, UserId = groupOneAgent.Id },
            new AgentGroupMember { AgentGroupId = groupTwo.Id, UserId = groupTwoAgent.Id });
        var ticketType = await scope.Db.TicketTypes.FirstAsync(type => type.Id == 2);
        ticketType.AssignmentGroupId = groupTwo.Id;
        await scope.Db.SaveChangesAsync();

        var ticket = await service.CreateAsync(
            NewTicketRequest(typeId: 2),
            creator.Id,
            isStaff: false,
            isEngineer: false);

        Assert.Equal(groupTwoAgent.Id, ticket.AssigneeId);
        Assert.Equal(groupTwo.Id, ticket.AssigneeGroupId);
    }

    [Fact]
    public async Task AutoAssignmentFallsBackWhenGroupHasNoMembers()
    {
        await using var scope = await fixture.CreateScopeAsync();
        var service = CreateService(scope);
        await service.UpdateAssignmentSettingAsync(new UpdateAssignmentSettingRequest { Mode = "auto" });
        var creator = await CreateUserAsync(scope.Db);
        await CreateUserAsync(scope.Db, "agent");

        var emptyGroup = new AgentGroup { TenantId = scope.Db.GetCurrentTenantId(), Code = "empty", Name = "Пустая" };
        scope.Db.AgentGroups.Add(emptyGroup);
        await scope.Db.SaveChangesAsync();
        var ticketType = await scope.Db.TicketTypes.FirstAsync(type => type.Id == 2);
        ticketType.AssignmentGroupId = emptyGroup.Id;
        await scope.Db.SaveChangesAsync();

        var ticket = await service.CreateAsync(
            NewTicketRequest(typeId: 2),
            creator.Id,
            isStaff: false,
            isEngineer: false);

        Assert.NotNull(ticket.AssigneeId);
    }

    [Fact]
    public async Task ReassignUnavailableTicketsMovesOpenTicketsToAvailableAgent()
    {
        await using var scope = await fixture.CreateScopeAsync();
        var service = CreateService(scope);
        var creator = await CreateUserAsync(scope.Db);
        var leavingAgent = await CreateUserAsync(scope.Db, "agent");
        var remainingAgent = await CreateUserAsync(scope.Db, "agent");
        var ticket = await CreateTicketAsync(scope.Db, creator.Id, assigneeId: leavingAgent.Id);

        leavingAgent.IsActive = false;
        await scope.Db.SaveChangesAsync();
        await service.ReassignUnavailableTicketsAsync();

        var updated = await scope.Db.Tickets.FirstAsync(item => item.Id == ticket.Id);
        Assert.Equal(remainingAgent.Id, updated.AssigneeId);
        Assert.True(await scope.Db.TicketAuditLogs.AnyAsync(log =>
            log.TicketId == ticket.Id && log.FieldName == "autoAssigned" &&
            log.NewValue!.Contains("assignee-deactivated")));
    }

    [Fact]
    public async Task ReassignUnavailableTicketsSkipsClosedTickets()
    {
        await using var scope = await fixture.CreateScopeAsync();
        var service = CreateService(scope);
        var creator = await CreateUserAsync(scope.Db);
        var leavingAgent = await CreateUserAsync(scope.Db, "agent");
        await CreateUserAsync(scope.Db, "agent");
        var ticket = await CreateTicketAsync(scope.Db, creator.Id, assigneeId: leavingAgent.Id, statusId: 5);

        leavingAgent.IsActive = false;
        await scope.Db.SaveChangesAsync();
        await service.ReassignUnavailableTicketsAsync();

        var updated = await scope.Db.Tickets.FirstAsync(item => item.Id == ticket.Id);
        Assert.Equal(leavingAgent.Id, updated.AssigneeId);
    }

    [Fact]
    public async Task ManualAssignmentRequiresConfiguredAssigner()
    {
        await using var scope = await fixture.CreateScopeAsync();
        var service = CreateService(scope);
        var creator = await CreateUserAsync(scope.Db);
        var manager = await CreateUserAsync(scope.Db, "manager");
        var otherManager = await CreateUserAsync(scope.Db, "manager");
        var targetAgent = await CreateUserAsync(scope.Db, "agent");
        var ticket = await CreateTicketAsync(scope.Db, creator.Id);
        await service.UpdateAssignmentSettingAsync(new UpdateAssignmentSettingRequest
        {
            Mode = "manual",
            ManualAssignerUserId = manager.Id
        });

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => service.AssignAsync(
            ticket.Id,
            new AssignTicketRequest { AssigneeId = targetAgent.Id },
            otherManager.Id));

        var assigned = await service.AssignAsync(
            ticket.Id,
            new AssignTicketRequest { AssigneeId = targetAgent.Id },
            manager.Id);

        Assert.Equal(targetAgent.Id, assigned!.AssigneeId);
    }

    [Fact]
    public async Task AssignmentSettingRejectsNonManagerManualAssigner()
    {
        await using var scope = await fixture.CreateScopeAsync();
        var service = CreateService(scope);
        var agent = await CreateUserAsync(scope.Db, "agent");

        await Assert.ThrowsAsync<ArgumentException>(() => service.UpdateAssignmentSettingAsync(
            new UpdateAssignmentSettingRequest { Mode = "manual", ManualAssignerUserId = agent.Id }));
    }

    [Fact]
    public async Task AssignmentHistoryReturnsAutoAssignedEntriesWithFilters()
    {
        await using var scope = await fixture.CreateScopeAsync();
        var service = CreateService(scope);
        await service.UpdateAssignmentSettingAsync(new UpdateAssignmentSettingRequest { Mode = "auto" });
        var creator = await CreateUserAsync(scope.Db);
        await CreateUserAsync(scope.Db, "agent");

        var ticket = await service.CreateAsync(
            NewTicketRequest(),
            creator.Id,
            isStaff: false,
            isEngineer: false);

        var history = await service.GetAssignmentHistoryAsync(ticket.AssigneeId, null, null);
        var entry = Assert.Single(history);
        Assert.Equal(ticket.Id, entry.TicketId);
        Assert.Equal(ticket.TicketNumber, entry.TicketNumber);
        Assert.Equal(ticket.AssigneeId, entry.NewAssigneeId);

        Assert.Empty(await service.GetAssignmentHistoryAsync(ticket.AssigneeId, DateTimeOffset.UtcNow.AddHours(1), null));
    }

    [Fact]
    public async Task AgentGroupsListReturnsMembersCount()
    {
        await using var scope = await fixture.CreateScopeAsync();
        var service = CreateService(scope);
        var agent = await CreateUserAsync(scope.Db, "agent");
        var group = new AgentGroup { TenantId = scope.Db.GetCurrentTenantId(), Code = "net", Name = "Сеть" };
        scope.Db.AgentGroups.Add(group);
        await scope.Db.SaveChangesAsync();
        scope.Db.AgentGroupMembers.Add(new AgentGroupMember { AgentGroupId = group.Id, UserId = agent.Id });
        await scope.Db.SaveChangesAsync();

        var groups = await service.GetAgentGroupsAsync();
        var option = Assert.Single(groups, item => item.Id == group.Id);
        Assert.Equal(1, option.MemberCount);
    }

    [Fact]
    public async Task AutoAssignmentOnCreatePicksLeastLoadedAgent()
    {
        await using var scope = await fixture.CreateScopeAsync();
        var service = CreateService(scope);
        await service.UpdateAssignmentSettingAsync(new UpdateAssignmentSettingRequest { Mode = "auto" });
        var creator = await CreateUserAsync(scope.Db);
        var busyAgent = await CreateUserAsync(scope.Db, "agent");
        var freeAgent = await CreateUserAsync(scope.Db, "agent");
        await CreateTicketAsync(scope.Db, creator.Id, assigneeId: busyAgent.Id);

        var ticket = await service.CreateAsync(
            NewTicketRequest(),
            creator.Id,
            isStaff: false,
            isEngineer: false);

        Assert.Equal(freeAgent.Id, ticket.AssigneeId);
        Assert.True(await scope.Db.TicketAuditLogs.AnyAsync(log =>
            log.TicketId == ticket.Id && log.FieldName == "autoAssigned"));
    }

    [Fact]
    public async Task AutoAssignmentIsSkippedInManualMode()
    {
        await using var scope = await fixture.CreateScopeAsync();
        var service = CreateService(scope);
        var creator = await CreateUserAsync(scope.Db);
        await CreateUserAsync(scope.Db, "agent");
        await service.UpdateAssignmentSettingAsync(new UpdateAssignmentSettingRequest { Mode = "manual" });

        var ticket = await service.CreateAsync(
            NewTicketRequest(),
            creator.Id,
            isStaff: false,
            isEngineer: false);

        Assert.Null(ticket.AssigneeId);
        Assert.False(await scope.Db.TicketAuditLogs.AnyAsync(log =>
            log.TicketId == ticket.Id && log.FieldName == "autoAssigned"));
    }

    [Theory]
    [InlineData("manager")]
    [InlineData("admin")]
    public async Task AutoAssignmentAppliesConfiguredRolesAndExclusions(string role)
    {
        await using var scope = await fixture.CreateScopeAsync();
        var service = CreateService(scope);
        var settings = new ServiceDeskSettingsService(scope.Db);
        var requester = await CreateUserAsync(scope.Db);
        var actor = await CreateUserAsync(scope.Db, role == "manager" ? "admin" : "manager");
        var engineer = await CreateUserAsync(scope.Db, "agent");
        var excluded = await CreateUserAsync(scope.Db, role);
        var candidate = await CreateUserAsync(scope.Db, role);

        await settings.UpdateAsync(new UpdateServiceDeskSettingsRequest
        {
            AutoAssignmentRoles = [role],
            AutoAssignmentExcludedUserIds = [excluded.Id],
        }, canManageAdminCreation: true);
        scope.Db.ChangeTracker.Clear();

        var saved = await settings.GetAsync(canManageAdminCreation: true);
        Assert.Equal(new[] { role }, saved.AutoAssignmentRoles);
        Assert.Equal(new[] { excluded.Id }, saved.AutoAssignmentExcludedUserIds);

        var created = await service.CreateAsync(NewTicketRequest(), requester.Id, isStaff: false, isEngineer: false);
        Assert.Equal(candidate.Id, created.AssigneeId);
        var manual = await service.AssignAsync(created.Id, new AssignTicketRequest { AssigneeId = engineer.Id }, actor.Id);
        Assert.Equal(engineer.Id, manual!.AssigneeId);
        var redistributed = await service.AutoAssignAsync(created.Id, actor.Id);
        Assert.Equal(candidate.Id, redistributed!.AssigneeId);

        await settings.UpdateAsync(new UpdateServiceDeskSettingsRequest
        {
            AutoAssignmentExcludedUserIds = [excluded.Id, candidate.Id],
        }, canManageAdminCreation: true);

        var unassigned = await service.CreateAsync(NewTicketRequest(), requester.Id, isStaff: false, isEngineer: false);
        Assert.Null(unassigned.AssigneeId);
        await Assert.ThrowsAsync<InvalidOperationException>(() => service.AutoAssignAsync(unassigned.Id, actor.Id));

        await service.ReassignTicketsFromUserAsync(candidate.Id, actor.Id);
        Assert.Null(await scope.Db.Tickets.Where(ticket => ticket.Id == created.Id)
            .Select(ticket => ticket.AssigneeId).SingleAsync());
    }

    [Fact]
    public async Task AutoAssignmentRejectsUnsupportedRolesAndUnknownExclusions()
    {
        await using var scope = await fixture.CreateScopeAsync();
        var settings = new ServiceDeskSettingsService(scope.Db);

        await Assert.ThrowsAsync<ArgumentException>(() => settings.UpdateAsync(
            new UpdateServiceDeskSettingsRequest { AutoAssignmentRoles = [] }, canManageAdminCreation: true));
        await Assert.ThrowsAsync<ArgumentException>(() => settings.UpdateAsync(
            new UpdateServiceDeskSettingsRequest { AutoAssignmentRoles = ["portal_user"] }, canManageAdminCreation: true));
        await Assert.ThrowsAsync<ArgumentException>(() => settings.UpdateAsync(
            new UpdateServiceDeskSettingsRequest { AutoAssignmentExcludedUserIds = [int.MaxValue] }, canManageAdminCreation: true));
    }

    [Fact]
    public async Task ManualAutoAssignEndpointReassignsToLeastLoadedAgent()
    {
        await using var scope = await fixture.CreateScopeAsync();
        var service = CreateService(scope);
        await service.UpdateAssignmentSettingAsync(new UpdateAssignmentSettingRequest { Mode = "auto" });
        var creator = await CreateUserAsync(scope.Db);
        var manager = await CreateUserAsync(scope.Db, "manager");
        var busyAgent = await CreateUserAsync(scope.Db, "agent");
        var freeAgent = await CreateUserAsync(scope.Db, "agent");
        await CreateTicketAsync(scope.Db, creator.Id, assigneeId: busyAgent.Id);
        var target = await CreateTicketAsync(scope.Db, creator.Id, assigneeId: busyAgent.Id);

        var result = await service.AutoAssignAsync(target.Id, manager.Id);

        Assert.NotNull(result);
        Assert.Equal(freeAgent.Id, result!.AssigneeId);
        Assert.Equal(0, result.OpenTicketsCount);

        var assigned = await scope.Db.Tickets.FindAsync(target.Id);
        Assert.Equal(freeAgent.Id, assigned!.AssigneeId);
    }

    [Fact]
    public async Task AutoAssignWithoutActiveAgentsThrows()
    {
        await using var scope = await fixture.CreateScopeAsync();
        var service = CreateService(scope);
        var creator = await CreateUserAsync(scope.Db);
        var manager = await CreateUserAsync(scope.Db, "manager");
        var ticket = await CreateTicketAsync(scope.Db, creator.Id);

        await Assert.ThrowsAsync<InvalidOperationException>(() => service.AutoAssignAsync(ticket.Id, manager.Id));
    }

    [Fact]
    public async Task AssignmentSettingIsPersistedAndValidated()
    {
        await using var scope = await fixture.CreateScopeAsync();
        var service = CreateService(scope);
        var defaults = await service.GetAssignmentSettingAsync();
        Assert.Equal("auto", defaults.Mode);

        var updated = await service.UpdateAssignmentSettingAsync(new UpdateAssignmentSettingRequest { Mode = "manual" });
        Assert.Equal("manual", updated.Mode);

        var reloaded = await service.GetAssignmentSettingAsync();
        Assert.Equal("manual", reloaded.Mode);
    }

    [Fact]
    public async Task ManualEscalationIsRejectedWhenDisabledByRule()
    {
        await using var scope = await fixture.CreateScopeAsync();
        var service = CreateService(scope);
        var creator = await CreateUserAsync(scope.Db);
        var ticket = await CreateTicketAsync(scope.Db, creator.Id);
        await service.SetEscalationRuleAsync(
            ticket.TypeId,
            new UpdateEscalationRuleRequest { OnSlaBreach = false, OnManual = false, IsActive = true });

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => service.EscalateAsync(ticket.Id, creator.Id));
        Assert.Empty(await scope.Db.TicketEscalations.ToListAsync());
    }

    [Fact]
    public async Task EscalationRulesAndAssetHistoryReturnFilteredResults()
    {
        await using var scope = await fixture.CreateScopeAsync();
        var db = scope.Db;
        var service = CreateService(scope);
        var creator = await CreateUserAsync(db, "manager");
        var engineer = await CreateUserAsync(db, "agent");
        var asset = await CreateAssetAsync(db, AssetLifecycleStages.InUse);
        var ticket = await CreateTicketAsync(db, creator.Id, asset.Id, criticalityLevelId: 2);
        await service.AssignAsync(ticket.Id, new AssignTicketRequest { AssigneeId = engineer.Id }, creator.Id);

        var defaults = await service.GetEscalationRulesAsync();
        Assert.Equal(5, defaults.Count);
        Assert.Contains(defaults, rule => rule.TicketTypeId == ticket.TypeId && rule.OnManual && rule.IsActive);
        var eligibleManagers = await service.GetEscalationManagerOptionsAsync();
        Assert.Contains(eligibleManagers, manager => manager.Id == creator.Id && manager.RoleName == "Руководитель");
        Assert.DoesNotContain(eligibleManagers, manager => manager.Id == engineer.Id);
        await Assert.ThrowsAsync<ArgumentException>(() => service.SetEscalationRuleAsync(
            ticket.TypeId,
            new UpdateEscalationRuleRequest
            {
                OnSlaBreach = true,
                OnManual = true,
                IsActive = true,
                ManagerUserId = engineer.Id
            }));
        await Assert.ThrowsAsync<ArgumentException>(() => service.SetEscalationRuleAsync(
            ticket.TypeId,
            new UpdateEscalationRuleRequest { OnSlaBreach = true, OnManual = true, IsActive = true }));

        await service.SetEscalationRuleAsync(
            ticket.TypeId,
            new UpdateEscalationRuleRequest { OnSlaBreach = false, OnManual = false, IsActive = false });
        var disabled = await service.GetEscalationRulesAsync();
        Assert.Contains(disabled, rule =>
            rule.TicketTypeId == ticket.TypeId && !rule.OnSlaBreach && !rule.OnManual && !rule.IsActive);

        var history = await service.GetAssetTicketHistoryAsync(
            asset.Id,
            search: null,
            typeId: 1,
            statusId: 1,
            criticalityLevelId: 2,
            assigneeId: engineer.Id,
            dateFrom: DateOnly.FromDateTime(DateTime.UtcNow.AddDays(-1)),
            dateTo: DateOnly.FromDateTime(DateTime.UtcNow.AddDays(1)));

        var item = Assert.Single(history!);
        Assert.Equal(ticket.Id, item.Id);
        Assert.Equal(engineer.FullName, item.AssigneeName);
        Assert.Equal(2, item.CriticalityLevelId);

        db.TicketEscalations.Add(new TicketEscalation
        {
            TicketId = ticket.Id,
            InitiatorUserId = creator.Id,
            Reason = "OnManual",
            FromCriticalityLevelId = 2,
            ToCriticalityLevelId = 3,
            NotifiedUserIds = JsonSerializer.Serialize(new[] { engineer.Id }),
            EscalatedAt = DateTimeOffset.UtcNow,
            AcceptedByUserId = engineer.Id,
            AcceptedAt = DateTimeOffset.UtcNow,
        });
        await db.SaveChangesAsync();

        var escalation = Assert.Single(await service.GetEscalationHistoryAsync());
        Assert.Equal(ticket.TicketNumber, escalation.TicketNumber);
        Assert.Equal(creator.FullName, escalation.Initiator);
        Assert.Equal("OnManual", escalation.Reason);
        Assert.Equal(new[] { engineer.FullName }, escalation.Recipients);
        Assert.Equal(engineer.FullName, escalation.AcceptedBy);
    }

    [Fact]
    public async Task ServiceDeskHeadCanBeReadAndReplaced()
    {
        await using var scope = await fixture.CreateScopeAsync();
        var service = CreateService(scope);
        var firstEngineer = await CreateUserAsync(scope.Db, "manager");
        var secondEngineer = await CreateUserAsync(scope.Db, "manager");

        var firstSetting = await service.SetServiceDeskHeadAsync(
            new SetServiceDeskHeadRequest { UserId = firstEngineer.Id });
        var current = await service.GetServiceDeskHeadAsync();
        var replaced = await service.SetServiceDeskHeadAsync(
            new SetServiceDeskHeadRequest { UserId = secondEngineer.Id });

        Assert.Equal(firstEngineer.Id, firstSetting!.UserId);
        Assert.Equal(firstEngineer.Username, current!.Login);
        Assert.Equal(secondEngineer.Id, replaced!.UserId);
        Assert.Equal(1, await scope.Db.ServiceDeskHeadSettings.CountAsync());
    }

    [Fact]
    public async Task ServiceDeskHeadSettingIsIsolatedByTenant()
    {
        await using var scope = await fixture.CreateScopeAsync();
        var service = CreateService(scope);
        var tenantOneEngineer = await CreateUserAsync(scope.Db, "manager");
        await service.SetServiceDeskHeadAsync(new SetServiceDeskHeadRequest { UserId = tenantOneEngineer.Id });

        await CreateTenantAsync(scope.Db, 2);
        scope.Db.ChangeTracker.Clear();
        scope.Db.SetTenantId(2);
        var tenantTwoEngineer = await CreateUserAsync(scope.Db, "manager");
        await service.SetServiceDeskHeadAsync(new SetServiceDeskHeadRequest { UserId = tenantTwoEngineer.Id });
        Assert.Equal(2, await scope.Db.ServiceDeskHeadSettings.IgnoreQueryFilters().CountAsync());

        scope.Db.ChangeTracker.Clear();
        scope.Db.SetTenantId(1);
        Assert.Equal(tenantOneEngineer.Id, (await service.GetServiceDeskHeadAsync())!.UserId);
        scope.Db.ChangeTracker.Clear();
        scope.Db.SetTenantId(2);
        Assert.Equal(tenantTwoEngineer.Id, (await service.GetServiceDeskHeadAsync())!.UserId);
    }

    [Fact]
    public async Task ServiceDeskHeadMustBeActiveManager()
    {
        await using var scope = await fixture.CreateScopeAsync();
        var service = CreateService(scope);
        var portalUser = await CreateUserAsync(scope.Db);
        var disabledEngineer = await CreateUserAsync(scope.Db, "manager", isActive: false);

        await Assert.ThrowsAsync<ArgumentException>(() =>
            service.SetServiceDeskHeadAsync(new SetServiceDeskHeadRequest { UserId = portalUser.Id }));
        await Assert.ThrowsAsync<ArgumentException>(() =>
            service.SetServiceDeskHeadAsync(new SetServiceDeskHeadRequest { UserId = disabledEngineer.Id }));
        Assert.Null(await service.GetServiceDeskHeadAsync());
    }

    private static TicketService CreateService(TicketServiceTestScope scope)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["FileStorage:TicketAttachmentsPath"] = scope.StoragePath
            })
            .Build();
        return new TicketService(scope.Db, new PhysicalTicketAttachmentStorage(configuration));
    }

    private static Task<EscalationRuleResponse?> ConfigureEscalationRuleAsync(
        TicketService service,
        int ticketTypeId,
        int supportHeadId) =>
        service.SetEscalationRuleAsync(
            ticketTypeId,
            new UpdateEscalationRuleRequest
            {
                OnSlaBreach = true,
                OnManual = true,
                IsActive = true,
                ManagerUserId = supportHeadId
            });

    private static async Task SetEscalationRuleDirectlyAsync(
        ItsmDbContext db,
        int ticketTypeId,
        int? supportHeadId)
    {
        var rule = await db.EscalationRules
            .FirstOrDefaultAsync(item => item.TicketTypeId == ticketTypeId);
        if (rule is null)
        {
            rule = new EscalationRule { TicketTypeId = ticketTypeId };
            db.EscalationRules.Add(rule);
        }

        rule.ManagerUserId = supportHeadId;
        rule.OnSlaBreach = true;
        rule.OnManual = true;
        rule.IsActive = true;
        await db.SaveChangesAsync();
    }

    private static FormTemplatesController CreateFormTemplatesController(ItsmDbContext db, string role = "admin") =>
        new(db)
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext
                {
                    User = new ClaimsPrincipal(new ClaimsIdentity(
                        [new Claim(ClaimTypes.Role, role)],
                        "test"))
                }
            }
        };

    private static List<FormTemplatesController.FormFieldSchemaRequest> RequiredBuiltInFields() =>
    [
        new()
        {
            Id = "subject",
            Name = "Тема",
            Type = "string",
            Required = true,
            VisibleToRequester = true,
            Immutable = true
        },
        new()
        {
            Id = "description",
            Name = "Описание",
            Type = "textarea",
            Required = true,
            VisibleToRequester = true,
            Immutable = true
        },
        new()
        {
            Id = "criticality",
            Name = "Критичность",
            Type = "dictionary",
            Required = true,
            VisibleToRequester = true,
            Immutable = true
        }
    ];

    private static async Task<User> CreateUserAsync(
        ItsmDbContext db,
        string? roleCode = null,
        bool isActive = true)
    {
        var suffix = Guid.NewGuid().ToString("N");
        var user = new User
        {
            Username = $"user-{suffix}",
            Email = $"user-{suffix}@itsm.local",
            FullName = $"Test User {suffix[..8]}",
            TenantId = db.GetCurrentTenantId(),
            IsActive = isActive,
            Status = "Verified"
        };
        db.Users.Add(user);
        await db.SaveChangesAsync();

        if (roleCode is not null)
        {
            var roleId = await db.SystemRoles
                .Where(role => role.Code == roleCode)
                .Select(role => role.Id)
                .SingleAsync();
            db.UserRoleMappings.Add(new UserRoleMapping { UserId = user.Id, RoleId = roleId });
            await db.SaveChangesAsync();
        }

        return user;
    }

    private static async Task CreateTenantAsync(ItsmDbContext db, int tenantId)
    {
        db.Tenants.Add(new Tenant
        {
            Id = tenantId,
            Code = $"tenant-{tenantId}",
            Name = $"Tenant {tenantId}"
        });
        await db.SaveChangesAsync();
    }

    private static async Task<Asset> CreateAssetAsync(ItsmDbContext db, string stage)
    {
        var asset = new Asset
        {
            InventoryNumber = $"INV-{Guid.NewGuid():N}",
            Name = "Integration test asset",
            LifecycleStage = stage,
            TenantId = db.GetCurrentTenantId()
        };
        if (stage == AssetLifecycleStages.InStock)
            asset.WarehouseId = await CreateWarehouseAsync(db);
        else if (stage == AssetLifecycleStages.InUse)
            asset.AssignedUserId = (await CreateUserAsync(db)).Id;

        db.Assets.Add(asset);
        await db.SaveChangesAsync();
        return asset;
    }

    private static async Task<int> CreateWarehouseAsync(ItsmDbContext db)
    {
        var tenantId = db.GetCurrentTenantId();
        var dictionary = await db.Dictionaries.IgnoreQueryFilters()
            .FirstOrDefaultAsync(item => item.TenantId == tenantId && item.Code == "warehouses");
        if (dictionary is null)
        {
            dictionary = new itsm.Domain.Entities.Dictionary
            {
                TenantId = tenantId,
                Code = "warehouses",
                Name = "Склады",
                IsSystem = true
            };
            db.Dictionaries.Add(dictionary);
            await db.SaveChangesAsync();
        }

        var warehouse = new DictionaryValue
        {
            DictionaryId = dictionary.Id,
            Code = $"test-{Guid.NewGuid():N}",
            Name = "Тестовый склад"
        };
        db.DictionaryValues.Add(warehouse);
        await db.SaveChangesAsync();
        return warehouse.Id;
    }

    private static async Task<Ticket> CreateTicketAsync(
        ItsmDbContext db,
        int creatorId,
        int? assetId = null,
        int? criticalityLevelId = null,
        int typeId = 1,
        int statusId = 1,
        int? assigneeId = null)
    {
        var ticket = new Ticket
        {
            TicketNumber = TicketNumberGenerator.Generate(),
            Title = "Integration test ticket",
            Description = "Ticket created by an integration test.",
            TypeId = typeId,
            StatusId = statusId,
            Priority = "High",
            CreatorId = creatorId,
            TenantId = db.GetCurrentTenantId(),
            AssetId = assetId,
            AssigneeId = assigneeId,
            CriticalityLevelId = criticalityLevelId
        };
        db.Tickets.Add(ticket);
        await db.SaveChangesAsync();
        return ticket;
    }

    private static async Task<Guid> CreateExpiredUploadAsync(
        TicketService service,
        ItsmDbContext db,
        int ticketId,
        int userId)
    {
        var content = new MemoryStream(Encoding.UTF8.GetBytes("expired upload"));
        await using (content)
        {
            var upload = await service.UploadAttachmentAsync(
                ticketId,
                userId,
                isStaff: false,
                "expired.txt",
                content,
                content.Length);
            Assert.NotNull(upload);
            var uploadId = Guid.ParseExact(upload.Id, "N");
            var uploadRecord = await db.TicketAttachmentUploads.SingleAsync(item => item.Id == uploadId);
            uploadRecord.ExpiresAt = DateTimeOffset.UtcNow.AddMinutes(-1);
            await db.SaveChangesAsync();
            return uploadId;
        }
    }

    private static CreateTicketRequest NewTicketRequest(int typeId = 1, int? assetId = null, int? requesterId = null) =>
        new()
        {
            Title = "Integration test ticket",
            Description = "Ticket created by an integration test.",
            TypeId = typeId,
            Priority = "High",
            AssetId = assetId,
            RequesterId = requesterId,
            CustomFieldsData = null
        };
}
