import { TestBed } from '@angular/core/testing';
import { of } from 'rxjs';
import { WorkspaceService } from '../../core/workspace/workspace.service';
import { AssetRecord, TicketFormDefinition } from '../../core/workspace/workspace.models';
import { DynamicTicketFormComponent } from './dynamic-ticket-form';

describe('DynamicTicketFormComponent', () => {
    it('reactively hides conditional fields and excludes them from submitted custom values', () => {
        TestBed.configureTestingModule({
            imports: [DynamicTicketFormComponent],
            providers: [{ provide: WorkspaceService, useValue: { getAssets: () => of([]), getAssetClasses: () => of([]) } }],
        });
        const fixture = TestBed.createComponent(DynamicTicketFormComponent);
        fixture.componentRef.setInput('definition', {
            ticketTypeId: '4',
            ticketTypeName: 'Инцидент',
            fields: [
                { id: 'subject', name: 'Тема', type: 'string', required: true, visibleToRequester: true, immutable: true },
                { id: 'description', name: 'Описание', type: 'textarea', required: true, visibleToRequester: true, immutable: true },
                { id: 'criticality', name: 'Критичность', type: 'dictionary', required: true, visibleToRequester: true, immutable: true, options: ['Средний'] },
                { id: 'kind', name: 'Тип', type: 'dictionary', required: true, visibleToRequester: true, options: ['Инцидент', 'Запрос'] },
                {
                    id: 'address',
                    name: 'Адрес',
                    type: 'string',
                    required: true,
                    visibleToRequester: true,
                    conditionFieldId: 'kind',
                    conditionOperator: 'equals',
                    conditionValue: 'Инцидент',
                },
            ],
        } satisfies TicketFormDefinition);
        fixture.detectChanges();

        const component = fixture.componentInstance;
        expect(component.isFieldVisible(component.displayedFields[4]!)).toBe(false);
        component.controlFor(component.displayedFields[0]!).setValue('Сбой');
        component.controlFor(component.displayedFields[1]!).setValue('Описание');
        component.controlFor(component.displayedFields[2]!).setValue('Средний');
        component.controlFor(component.displayedFields[3]!).setValue('Инцидент');
        fixture.detectChanges();

        const address = component.displayedFields[4]!;
        expect(component.isFieldVisible(address)).toBe(true);
        expect(component.getSubmission()).toBeNull();
        component.controlFor(address).setValue('Москва');

        expect(component.getSubmission()?.fields).toEqual({ kind: 'Инцидент', address: 'Москва' });

        component.controlFor(component.displayedFields[3]!).setValue('Запрос');
        expect(component.isFieldVisible(address)).toBe(false);
        expect(component.getSubmission()?.fields).toEqual({ kind: 'Запрос' });
    });

    it('sends an immutable asset field as the ticket asset id', () => {
        TestBed.configureTestingModule({
            imports: [DynamicTicketFormComponent],
            providers: [{ provide: WorkspaceService, useValue: { getAssets: () => of([]), getAssetClasses: () => of([]) } }],
        });
        const fixture = TestBed.createComponent(DynamicTicketFormComponent);
        fixture.componentRef.setInput('definition', {
            ticketTypeId: '5',
            ticketTypeName: 'Тикет на ремонт',
            fields: [
                { id: 'subject', name: 'Тема', type: 'string', required: true, visibleToRequester: true, immutable: true },
                { id: 'description', name: 'Описание', type: 'textarea', required: true, visibleToRequester: true, immutable: true },
                { id: 'criticality', name: 'Критичность', type: 'dictionary', required: true, visibleToRequester: true, immutable: true, options: ['Средний'] },
                { id: 'asset', name: 'Актив', type: 'asset', required: true, visibleToRequester: true, immutable: true },
            ],
        } satisfies TicketFormDefinition);
        fixture.detectChanges();

        const component = fixture.componentInstance;
        component.controlFor(component.displayedFields[0]!).setValue('Ремонт');
        component.controlFor(component.displayedFields[1]!).setValue('Описание');
        component.controlFor(component.displayedFields[2]!).setValue('Средний');
        component.controlFor(component.displayedFields[3]!).setValue(42);

        const submission = component.getSubmission();
        expect(submission?.assetId).toBe('42');
        expect(submission?.fields).toEqual({});
    });

    it('filters assets by selected class and searchable asset details while submitting its API id', () => {
        const asset: AssetRecord = {
            id: 'INV-42',
            recordId: '42',
            name: 'Ноутбук ThinkPad',
            owner: 'Анна Белова',
            status: 'В эксплуатации',
            type: 'Ноутбук',
            className: 'Ноутбук',
            assetClassCode: 'laptop',
            serialNumber: 'SN-42',
        };
        TestBed.configureTestingModule({
            imports: [DynamicTicketFormComponent],
            providers: [{
                provide: WorkspaceService,
                useValue: {
                    getAssets: () => of([asset]),
                    getAssetClasses: () => of([
                        { id: 1, code: 'laptop', name: 'Ноутбук', active: true, attributes: [] },
                        { id: 2, code: 'monitor', name: 'Монитор', active: true, attributes: [] },
                    ]),
                },
            }],
        });
        const fixture = TestBed.createComponent(DynamicTicketFormComponent);
        fixture.componentRef.setInput('definition', {
            ticketTypeId: '5',
            ticketTypeName: 'Тикет на ремонт',
            fields: [
                { id: 'subject', name: 'Тема', type: 'string', required: true, visibleToRequester: true, immutable: true },
                { id: 'description', name: 'Описание', type: 'textarea', required: true, visibleToRequester: true, immutable: true },
                { id: 'criticality', name: 'Критичность', type: 'dictionary', required: true, visibleToRequester: true, immutable: true, options: ['Средний'] },
                { id: 'asset', name: 'Актив', type: 'asset', required: true, visibleToRequester: true, immutable: true },
            ],
        } satisfies TicketFormDefinition);
        fixture.detectChanges();

        const classSelect = fixture.nativeElement.querySelector('[aria-label="Тип актива для Актив"]') as HTMLSelectElement;
        expect(classSelect.options.length).toBe(3);
        classSelect.value = 'monitor';
        classSelect.dispatchEvent(new Event('change'));
        fixture.detectChanges();
        const assetSelect = fixture.nativeElement.querySelector('[aria-label="Актив"]') as HTMLSelectElement;
        expect(assetSelect.options.length).toBe(1);

        classSelect.value = 'laptop';
        classSelect.dispatchEvent(new Event('change'));
        fixture.detectChanges();

        const search = fixture.nativeElement.querySelector('[aria-label="Поиск актива для Актив"]') as HTMLInputElement;
        search.value = 'SN-42';
        search.dispatchEvent(new Event('input'));
        fixture.detectChanges();
        const filteredAssetSelect = fixture.nativeElement.querySelector('[aria-label="Актив"]') as HTMLSelectElement;
        expect(filteredAssetSelect.options.length).toBe(2);
        expect(filteredAssetSelect.options[1].textContent).toContain('Ноутбук ThinkPad');
        expect(filteredAssetSelect.options[1].textContent).toContain('INV-42');

        filteredAssetSelect.value = '42';
        filteredAssetSelect.dispatchEvent(new Event('change'));
        const component = fixture.componentInstance;
        component.controlFor(component.displayedFields[0]!).setValue('Ремонт');
        component.controlFor(component.displayedFields[1]!).setValue('Описание');
        component.controlFor(component.displayedFields[2]!).setValue('Средний');

        expect(component.getSubmission()?.assetId).toBe('42');
    });

    it('uses the requester-only asset list for repair requests', () => {
        const getAssets = vi.fn(() => of([]));
        const getAssetClasses = vi.fn(() => of([]));
        const getRepairAssets = vi.fn(() => of([{
            id: 'INV-42',
            recordId: '42',
            name: 'Ноутбук ThinkPad',
            owner: '',
            status: 'В эксплуатации',
            type: 'Ноутбук',
            className: 'Ноутбук',
            assetClassCode: 'laptop',
            assignedUserId: 7,
        }]));
        TestBed.configureTestingModule({
            imports: [DynamicTicketFormComponent],
            providers: [{
                provide: WorkspaceService,
                useValue: { getAssets, getAssetClasses, getRepairAssets },
            }],
        });
        const fixture = TestBed.createComponent(DynamicTicketFormComponent);
        fixture.componentRef.setInput('requesterAssetSelection', true);
        fixture.componentRef.setInput('definition', {
            ticketTypeId: '5',
            ticketTypeName: 'Тикет на ремонт',
            fields: [
                { id: 'asset', name: 'Актив', type: 'asset', required: true, visibleToRequester: true, immutable: true },
            ],
        } satisfies TicketFormDefinition);
        fixture.detectChanges();

        const component = fixture.componentInstance;
        const assetField = component.displayedFields[0]!;
        expect(component.activeAssetClasses.map(assetClass => assetClass.name)).toEqual(['Ноутбук']);
        const classSelect = fixture.nativeElement.querySelector('[aria-label="Тип актива для Актив"]') as HTMLSelectElement;
        classSelect.value = 'laptop';
        classSelect.dispatchEvent(new Event('change'));
        fixture.detectChanges();
        expect(component.filteredAssetsFor(assetField).map(asset => asset.recordId)).toEqual(['42']);
        expect(getRepairAssets).toHaveBeenCalledOnce();
        expect(getAssets).not.toHaveBeenCalled();
        expect(getAssetClasses).not.toHaveBeenCalled();
    });
});
