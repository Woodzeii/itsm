import { CommonModule } from '@angular/common';
import { Component, EventEmitter, Input, OnChanges, Output, SimpleChanges, inject } from '@angular/core';
import { FormControl, FormRecord, ReactiveFormsModule, ValidatorFn, Validators } from '@angular/forms';
import { Subscription, forkJoin, map } from 'rxjs';
import { WorkspaceService } from '../../core/workspace/workspace.service';
import { AssetClassOption, AssetRecord, FormFieldDefinition, TicketFormDefinition } from '../../core/workspace/workspace.models';

export interface DynamicTicketFormSubmission {
    title: string;
    description: string;
    priority: string;
    fields: Record<string, string | number | boolean | null>;
    files: File[];
    assetId?: string;
}

@Component({
    selector: 'app-dynamic-ticket-form',
    standalone: true,
    imports: [CommonModule, ReactiveFormsModule],
    template: `
      @if (definition) {
        <div class="dynamic-fields" [formGroup]="form">
          @for (field of displayedFields; track field.id) {
            @if (isFieldVisible(field)) {
              <label [class.wide]="field.type === 'textarea'">
                <span>{{ field.name }} @if (field.required) { <b class="required">*</b> }</span>
                @if (field.hint) { <small>{{ field.hint }}</small> }
                @if (field.type === 'textarea') {
                  <textarea [formControl]="controlFor(field)" [attr.aria-label]="field.name"></textarea>
                } @else if (field.type === 'boolean') {
                  <span class="boolean-control"><input type="checkbox" [formControl]="controlFor(field)" /> {{ field.name }}</span>
                } @else if (field.type === 'asset') {
                  <select [attr.aria-label]="'Тип актива для ' + field.name"
                    [value]="selectedAssetClassCode(field)" (change)="setAssetClass(field, $event)">
                    <option value="">Выберите тип актива</option>
                    @for (assetClass of activeAssetClasses; track assetClass.code) {
                      <option [value]="assetClass.code">{{ assetClass.name }}</option>
                    }
                  </select>
                  @if (!assetsLoading && !assetsError && !activeAssetClasses.length) {
                    <small>Типы активов не найдены.</small>
                  }
                  @if (selectedAssetClassCode(field)) {
                    <input type="search" [attr.aria-label]="'Поиск актива для ' + field.name"
                      [value]="assetSearch(field)" (input)="setAssetSearch(field, $event)"
                      placeholder="Название, инвентарный или серийный номер" />
                    <select [formControl]="controlFor(field)" [attr.aria-label]="field.name">
                      <option value="">Выберите актив</option>
                      @for (asset of filteredAssetsFor(field); track asset.recordId || asset.id) {
                        <option [value]="asset.recordId || asset.id">{{ assetOptionLabel(asset) }}</option>
                      }
                    </select>
                    @if (!assetsLoading && !assetsError && !filteredAssetsFor(field).length) {
                      <small>Активы выбранного типа не найдены.</small>
                    }
                  }
                  @if (assetsLoading) { <small>Загружаем активы...</small> }
                  @if (assetsError) { <small class="field-error">{{ assetsError }}</small> }
                } @else if (isSelectField(field)) {
                  <select [formControl]="controlFor(field)" [attr.aria-label]="field.name">
                    <option value="">Выберите значение</option>
                    @for (option of optionsFor(field); track option) { <option [value]="option">{{ option }}</option> }
                  </select>
                } @else if (field.type === 'file') {
                  <input type="file" [attr.aria-label]="field.name" (change)="setFileName(field, $event)" />
                  @if (controlFor(field).value) { <small>{{ controlFor(field).value }}</small> }
                } @else {
                  <input [type]="inputType(field)" [formControl]="controlFor(field)" [attr.aria-label]="field.name" />
                }
                @if (controlFor(field).invalid && (controlFor(field).touched || submitted)) {
                  <small class="field-error">{{ field.required && isEmpty(controlFor(field).value) ? 'Заполните поле.' : 'Проверьте значение поля.' }}</small>
                }
              </label>
            }
          }
        </div>
      }
    `,
    styles: [`
      :host { display: contents; }
      .dynamic-fields { display: contents; }
      label { display: grid; align-content: start; gap: 7px; color: #566171; font-size: 10px; font-weight: 600; }
      label.wide { grid-column: 1 / -1; }
      label > span:first-child { color: #566171; }
      label small { color: #8792a0; font-size: 9px; font-weight: 400; line-height: 1.4; }
      input:not([type=checkbox]):not([type=file]), select, textarea { width: 100%; min-height: 38px; box-sizing: border-box; padding: 8px 10px; border: 1px solid #dce2e9; border-radius: 5px; background: #fff; color: #394352; font-size: 11px; font-weight: 400; }
      textarea { min-height: 100px; resize: vertical; }
      .boolean-control { display: flex; align-items: center; gap: 7px; min-height: 38px; font-weight: 400; }
      .required { color: #c84c4c; }
      .field-error { color: #a93232; }
    `],
})
export class DynamicTicketFormComponent implements OnChanges {
    @Input() definition: TicketFormDefinition | null = null;
    @Input() criticalities: string[] = [];
    @Input() defaultPriority = 'Средний';
    @Input() includeEngineerFields = false;
    @Input() requesterAssetSelection = false;
    @Input() repairAssetSelection = false;
    @Output() validityChange = new EventEmitter<boolean>();

    readonly form = new FormRecord<FormControl<unknown>>({});
    submitted = false;
    assetsLoading = false;
    assetsError = '';
    assets: AssetRecord[] = [];
    assetClasses: AssetClassOption[] = [];
    private formChanges?: Subscription;
    private readonly selectedFiles = new Map<string, File>();
    private readonly assetClassSelections = new Map<string, string>();
    private readonly assetSearchQueries = new Map<string, string>();
    private readonly workspace = inject(WorkspaceService);
    private assetOptionsRequestMode: string | null = null;
    private assetOptionsRequestVersion = 0;

    get displayedFields(): FormFieldDefinition[] {
        return (this.definition?.fields ?? []).filter(field => this.includeEngineerFields || field.visibleToRequester);
    }

    get isValid(): boolean { return this.form.valid; }

    ngOnChanges(changes: SimpleChanges): void {
        if (changes['definition'] || changes['includeEngineerFields']) {
            this.initializeControls();
        }
        if (changes['definition'] || changes['includeEngineerFields'] || changes['requesterAssetSelection'] || changes['repairAssetSelection'])
            this.loadAssetOptions();
    }

    controlFor(field: FormFieldDefinition): FormControl<unknown> {
        return this.form.controls[field.id]!;
    }

    isSelectField(field: FormFieldDefinition): boolean {
        return field.type === 'dictionary' && this.optionsFor(field).length > 0;
    }

    optionsFor(field: FormFieldDefinition): string[] {
        if (field.options?.length) return field.options;
        return this.isCriticality(field) ? this.criticalities : [];
    }

    inputType(field: FormFieldDefinition): string {
        if (field.type === 'date' || field.type === 'number') return field.type;
        return 'text';
    }

    get activeAssetClasses(): AssetClassOption[] {
        return this.assetClasses.filter(assetClass => assetClass.active);
    }

    selectedAssetClassCode(field: FormFieldDefinition): string {
        return this.assetClassSelections.get(field.id) ?? '';
    }

    setAssetClass(field: FormFieldDefinition, event: Event): void {
        const select = event.target as HTMLSelectElement;
        this.assetClassSelections.set(field.id, select.value);
        this.assetSearchQueries.set(field.id, '');
        this.controlFor(field).setValue('');
    }

    assetSearch(field: FormFieldDefinition): string {
        return this.assetSearchQueries.get(field.id) ?? '';
    }

    setAssetSearch(field: FormFieldDefinition, event: Event): void {
        const input = event.target as HTMLInputElement;
        this.assetSearchQueries.set(field.id, input.value);
    }

    filteredAssetsFor(field: FormFieldDefinition): AssetRecord[] {
        const selectedClass = this.activeAssetClasses.find(assetClass => assetClass.code === this.selectedAssetClassCode(field));
        if (!selectedClass) return [];

        const query = this.assetSearch(field).trim().toLocaleLowerCase();
        return this.assets.filter(asset => {
            const matchesClass = asset.assetClassCode
                ? asset.assetClassCode.toLocaleLowerCase() === selectedClass.code.toLocaleLowerCase()
                : asset.className?.toLocaleLowerCase() === selectedClass.name.toLocaleLowerCase()
                    || asset.type.toLocaleLowerCase() === selectedClass.name.toLocaleLowerCase();
            const searchable = `${asset.name} ${asset.id} ${asset.inventoryNumber ?? ''} ${asset.serialNumber ?? ''} ${asset.owner}`.toLocaleLowerCase();
            return matchesClass && searchable.includes(query);
        });
    }

    assetOptionLabel(asset: AssetRecord): string {
        const identifiers = [asset.inventoryNumber || asset.id, asset.serialNumber].filter(Boolean);
        return identifiers.length ? `${asset.name} · ${identifiers.join(' · ')}` : asset.name;
    }

    isFieldVisible(field: FormFieldDefinition): boolean {
        if (!field.conditionFieldId) return true;
        const source = this.form.controls[field.conditionFieldId]?.value;
        if (source === null || source === undefined) return false;
        const sourceValue = String(source);
        switch (field.conditionOperator ?? 'equals') {
            case 'equals':
                return sourceValue === (field.conditionValue ?? '');
            case 'notEquals':
                return sourceValue !== (field.conditionValue ?? '');
            case 'greaterThan': {
                if (sourceValue === '') return false;
                const left = Number(sourceValue);
                const right = Number(field.conditionValue);
                return Number.isFinite(left) && Number.isFinite(right) && left > right;
            }
        }
    }

    setFileName(field: FormFieldDefinition, event: Event): void {
        const input = event.target as HTMLInputElement;
        const file = input.files?.[0];
        if (file) this.selectedFiles.set(field.id, file);
        else this.selectedFiles.delete(field.id);
        this.controlFor(field).setValue(file?.name ?? '');
    }

    validate(): boolean {
        this.submitted = true;
        this.updateValidators();
        this.form.markAllAsTouched();
        this.validityChange.emit(this.form.valid);
        return this.form.valid;
    }

    getSubmission(): DynamicTicketFormSubmission | null {
        if (!this.validate() || !this.definition) return null;

        const result: DynamicTicketFormSubmission = {
            title: '',
            description: '',
            priority: this.defaultPriority,
            fields: {},
            files: [],
        };
        for (const field of this.displayedFields) {
            if (!this.isFieldVisible(field)) continue;
            const value = this.controlFor(field).value;
            const builtIn = this.builtInKind(field);
            if (builtIn === 'title') result.title = String(value ?? '');
            else if (builtIn === 'description') result.description = String(value ?? '');
            else if (builtIn === 'priority') result.priority = String(value ?? '');
            else if (field.type === 'asset') {
                if (value !== null && value !== '') result.assetId = String(value);
                if (!field.immutable) result.fields[field.id] = this.toJsonValue(value);
            }
            else {
                result.fields[field.id] = this.toJsonValue(value);
                if (field.type === 'file') {
                    const file = this.selectedFiles.get(field.id);
                    if (file) result.files.push(file);
                }
            }
        }
        return result;
    }

    private initializeControls(): void {
        this.formChanges?.unsubscribe();
        this.selectedFiles.clear();
        this.assetClassSelections.clear();
        this.assetSearchQueries.clear();
        for (const id of Object.keys(this.form.controls)) this.form.removeControl(id);
        for (const field of this.displayedFields) {
            this.form.addControl(field.id, new FormControl<unknown>(this.initialValue(field)));
        }
        this.initializeAssetSelections();
        this.updateValidators();
        this.formChanges = this.form.valueChanges.subscribe(() => {
            this.updateValidators();
            this.validityChange.emit(this.form.valid);
        });
        this.submitted = false;
        this.validityChange.emit(this.form.valid);
    }

    private loadAssetOptions(): void {
        if (!this.displayedFields.some(field => field.type === 'asset')) {
            this.assetOptionsRequestMode = null;
            return;
        }
        const requestMode = this.repairAssetSelection ? 'repair' : (this.requesterAssetSelection ? 'requester' : 'staff');
        if (this.assetOptionsRequestMode === requestMode) return;
        this.assetOptionsRequestMode = requestMode;
        const requestVersion = ++this.assetOptionsRequestVersion;
        this.assetsLoading = true;
        this.assetsError = '';
        const options$ = this.requesterAssetSelection
            ? this.workspace.getRepairAssets().pipe(
                map(assets => ({ assets, assetClasses: this.assetClassesFromAssets(assets) })),
            )
            : this.repairAssetSelection
                ? forkJoin({
                    assets: this.workspace.getAssets(),
                    assetClasses: this.workspace.getAssetClasses(),
                })
                : forkJoin({
                    assets: this.workspace.getAssets(),
                    assetClasses: this.workspace.getAssetClasses(),
                });
        options$.subscribe({
            next: ({ assets, assetClasses }) => {
                if (requestVersion !== this.assetOptionsRequestVersion) return;
                this.assets = this.repairAssetSelection
                    ? assets.filter(asset => asset.lifecycle === 'На складе' || asset.lifecycle === 'В эксплуатации')
                    : assets;
                this.assetClasses = assetClasses;
                this.assetsLoading = false;
                this.initializeAssetSelections();
            },
            error: error => {
                if (requestVersion !== this.assetOptionsRequestVersion) return;
                this.assetsLoading = false;
                this.assetsError = `Не удалось загрузить список активов: ${error.message}`;
            },
        });
    }

    private assetClassesFromAssets(assets: AssetRecord[]): AssetClassOption[] {
        const classes = new Map<string, AssetClassOption>();
        for (const asset of assets) {
            const code = asset.assetClassCode || asset.className || asset.type;
            const name = asset.className || asset.type;
            if (!code || !name || classes.has(code)) continue;
            classes.set(code, { id: classes.size + 1, code, name, active: true, attributes: [] });
        }
        return [...classes.values()];
    }

    private initializeAssetSelections(): void {
        for (const field of this.displayedFields.filter(item => item.type === 'asset')) {
            const selectedValue = String(this.controlFor(field).value ?? '');
            const selectedAsset = this.assets.find(asset => (asset.recordId || asset.id) === selectedValue);
            if (!selectedAsset) continue;

            const assetClass = this.activeAssetClasses.find(item =>
                selectedAsset.assetClassCode
                    ? item.code.toLocaleLowerCase() === selectedAsset.assetClassCode.toLocaleLowerCase()
                    : item.name.toLocaleLowerCase() === (selectedAsset.className ?? selectedAsset.type).toLocaleLowerCase(),
            );
            if (assetClass) this.assetClassSelections.set(field.id, assetClass.code);
        }
    }

    private updateValidators(): void {
        for (const field of this.displayedFields) {
            const control = this.form.controls[field.id];
            if (!control) continue;
            const validators: ValidatorFn[] = [];
            if (this.isFieldVisible(field)) {
                if (field.required) validators.push(Validators.required);
            }
            control.setValidators(validators);
            control.updateValueAndValidity({ onlySelf: true, emitEvent: false });
        }
        this.form.updateValueAndValidity({ emitEvent: false });
    }

    private initialValue(field: FormFieldDefinition): unknown {
        const builtIn = this.builtInKind(field);
        if (builtIn === 'priority') return field.defaultValue || this.defaultPriority;
        if (field.type === 'boolean') return field.defaultValue?.toLocaleLowerCase() === 'true';
        if (field.type === 'number') {
            const value = Number(field.defaultValue);
            return field.defaultValue && Number.isFinite(value) ? value : null;
        }
        return field.defaultValue ?? '';
    }

    private builtInKind(field: FormFieldDefinition): 'title' | 'description' | 'priority' | null {
        const name = field.name.trim().toLocaleLowerCase();
        const id = field.id.trim().toLocaleLowerCase();
        if (name === 'тема' || id === 'subject' || id === 'title') return 'title';
        if (name === 'описание' || id === 'description') return 'description';
        if (name === 'критичность' || id === 'criticality' || id === 'priority') return 'priority';
        return null;
    }

    private isCriticality(field: FormFieldDefinition): boolean {
        return this.builtInKind(field) === 'priority';
    }

    isEmpty(value: unknown): boolean {
        return value === null || value === undefined || value === '' || (typeof value === 'string' && !value.trim());
    }

    private toJsonValue(value: unknown): string | number | boolean | null {
        if (typeof value === 'string' || typeof value === 'boolean') return value;
        if (typeof value === 'number' && Number.isFinite(value)) return value;
        return null;
    }
}
