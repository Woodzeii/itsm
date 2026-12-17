import { CommonModule } from '@angular/common';
import { Component, ElementRef, HostListener, Input, Output, EventEmitter, inject } from '@angular/core';

export interface MultiSelectOption {
    value: string;
    label: string;
    disabled?: boolean;
}

@Component({
    selector: 'app-multi-select-dropdown',
    standalone: true,
    imports: [CommonModule],
    template: `
      <div class="multi-select" [class.open]="open">
        <button type="button" class="trigger" [attr.aria-expanded]="open" (click)="toggle()">
          <span>{{ displayLabel }}</span><span class="chevron" aria-hidden="true">⌄</span>
        </button>
        @if (open) {
          <div class="popover" role="dialog">
            <div class="actions">
              <button type="button" (click)="selectAll()">Выбрать все</button>
              <button type="button" (click)="reset()">Сбросить</button>
            </div>
            <div class="options">
              @for (option of options; track option.value) {
                <label [class.disabled]="option.disabled">
                  <input type="checkbox"
                    [checked]="isSelected(option.value)"
                    [disabled]="option.disabled"
                    (change)="toggleOption(option.value)" />
                  <span>{{ option.label }}</span>
                </label>
              }
            </div>
          </div>
        }
      </div>
    `,
    styles: [`
      :host { display:block; min-width:170px; }
      .multi-select { position:relative; }
      .trigger { width:100%; min-height:34px; display:flex; align-items:center; justify-content:space-between; gap:8px; padding:7px 9px; border:1px solid #dce2e9; border-radius:5px; background:#fff; color:#394352; font-size:10px; cursor:pointer; }
      .chevron { color:#8792a0; font-size:12px; }
      .popover { position:absolute; z-index:50; top:calc(100% + 4px); left:0; min-width:220px; max-height:280px; overflow:hidden; border:1px solid #dce2e9; border-radius:7px; background:#fff; box-shadow:0 8px 24px rgba(32,39,52,.14); }
      .actions { display:flex; justify-content:flex-end; gap:8px; padding:7px 9px; border-bottom:1px solid #edf0f4; }
      .actions button { border:0; background:none; color:#2563eb; font-size:10px; cursor:pointer; }
      .options { max-height:220px; overflow:auto; padding:5px; }
      .options label { display:flex; align-items:center; gap:8px; min-height:32px; padding:4px 6px; border-radius:4px; color:#394352; font-size:10px; cursor:pointer; }
      .options label:hover { background:#f5f7fa; }
      .options label.disabled { opacity:.55; cursor:not-allowed; }
      input { width:14px; height:14px; }
    `],
})
export class MultiSelectDropdownComponent {
    @Input() options: MultiSelectOption[] = [];
    @Input() selectedValues: string[] = [];
    @Input() allLabel = 'Все';
    @Input() activeLabel = '';
    @Input() multipleLabel = 'Выбрано';
    @Output() selectedValuesChange = new EventEmitter<string[]>();

    open = false;
    private readonly elementRef = inject(ElementRef);

    get displayLabel(): string {
        if (!this.selectedValues.length) return this.allLabel;
        if (this.selectedValues.length === this.options.filter(option => !option.disabled).length) return this.allLabel;
        if (this.selectedValues.length === 1) {
            return this.options.find(option => option.value === this.selectedValues[0])?.label ?? this.selectedValues[0];
        }
        return this.activeLabel || `${this.multipleLabel} (${this.selectedValues.length})`;
    }

    toggle(): void { this.open = !this.open; }
    isSelected(value: string): boolean { return this.selectedValues.includes(value); }

    toggleOption(value: string): void {
        const next = this.isSelected(value)
            ? this.selectedValues.filter(item => item !== value)
            : [...this.selectedValues, value];
        this.selectedValuesChange.emit(next);
    }

    selectAll(): void {
        this.selectedValuesChange.emit(this.options.filter(option => !option.disabled).map(option => option.value));
    }

    reset(): void { this.selectedValuesChange.emit([]); }

    @HostListener('document:click', ['$event'])
    onDocumentClick(event: Event): void {
        if (this.open && !this.elementRef.nativeElement.contains(event.target)) this.open = false;
    }

    @HostListener('document:keydown.escape')
    onEscape(): void { this.open = false; }
}
