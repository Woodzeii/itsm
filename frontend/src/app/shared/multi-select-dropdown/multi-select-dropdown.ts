import { CommonModule } from '@angular/common';
import { Component, ElementRef, HostListener, Input, Output, EventEmitter, ViewChild } from '@angular/core';
import { OverlayModule } from '@angular/cdk/overlay';
import { ConnectedPosition } from '@angular/cdk/overlay';

export interface MultiSelectOption {
    value: string;
    label: string;
    disabled?: boolean;
}

@Component({
    selector: 'app-multi-select-dropdown',
    standalone: true,
    imports: [CommonModule, OverlayModule],
    template: `
      <div class="multi-select" [class.open]="open">
        <button type="button" cdkOverlayOrigin #origin="cdkOverlayOrigin" #trigger class="trigger" [attr.aria-expanded]="open" (click)="toggle()">
          <span>{{ displayLabel }}</span><span class="chevron" aria-hidden="true">⌄</span>
        </button>
        <ng-template cdkConnectedOverlay
          [cdkConnectedOverlayOrigin]="origin"
          [cdkConnectedOverlayOpen]="open"
          [cdkConnectedOverlayWidth]="triggerWidth"
          [cdkConnectedOverlayHasBackdrop]="false"
          [cdkConnectedOverlayPositions]="overlayPositions"
          (overlayOutsideClick)="close()"
          (detach)="open = false">
          <div class="popover" role="dialog" [style.width.px]="triggerWidth">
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
        </ng-template>
      </div>
    `,
    styles: [`
      :host { display:block; min-width:170px; }
      .multi-select { position:relative; }
      .trigger { width:100%; min-height:34px; display:flex; align-items:center; justify-content:space-between; gap:8px; padding:7px 9px; border:1px solid #dce2e9; border-radius:5px; background:var(--app-input-bg); color:var(--app-text); font-size:10px; cursor:pointer; }
      .chevron { color:#8792a0; font-size:12px; }
      .popover { min-width:220px; max-width:280px; border:1px solid var(--app-border); border-radius:7px; background:var(--app-surface); color:var(--app-text); box-shadow:0 8px 24px rgba(32,39,52,.14); box-sizing:border-box; }
      .actions { display:flex; justify-content:flex-end; gap:12px; padding:6px 12px; border-bottom:1px solid var(--app-divider); }
      .actions button { border:0; background:none; color:var(--app-primary); font-size:12px; cursor:pointer; }
      .options { padding:2px 0; }
      .options label { display:flex; align-items:center; gap:8px; min-height:32px; padding:6px 12px; box-sizing:border-box; border-radius:0; color:var(--app-text); font-size:11px; cursor:pointer; }
      .options label:hover { background:var(--app-hover); }
      .options label.disabled { opacity:.55; cursor:not-allowed; }
      input { width:16px; height:16px; }
    `],
})
export class MultiSelectDropdownComponent {
    @Input() options: MultiSelectOption[] = [];
    @Input() selectedValues: string[] = [];
    @Input() allLabel = 'Все';
    @Input() activeLabel = '';
    @Input() multipleLabel = 'Выбрано';
    @Input() defaultValues: string[] = [];
    @Output() selectedValuesChange = new EventEmitter<string[]>();

    open = false;
    triggerWidth = 220;
    @ViewChild('trigger') trigger?: ElementRef<HTMLButtonElement>;
    readonly overlayPositions: ConnectedPosition[] = [
        { originX: 'start', originY: 'bottom', overlayX: 'start', overlayY: 'top', offsetY: 4 },
        { originX: 'end', originY: 'bottom', overlayX: 'end', overlayY: 'top', offsetY: 4 },
    ];

    get displayLabel(): string {
        if (!this.selectedValues.length) return this.allLabel;
        if (this.defaultValues.length
            && this.selectedValues.length === this.defaultValues.length
            && this.defaultValues.every(value => this.selectedValues.includes(value))) {
            return this.activeLabel || this.multipleLabel;
        }
        if (this.selectedValues.length === this.options.filter(option => !option.disabled).length) return this.allLabel;
        if (this.selectedValues.length === 1) {
            return this.options.find(option => option.value === this.selectedValues[0])?.label ?? this.selectedValues[0];
        }
        return this.activeLabel || `${this.multipleLabel} (${this.selectedValues.length})`;
    }

    toggle(): void {
        this.open = !this.open;
        if (this.open && this.trigger) {
            this.triggerWidth = Math.max(220, this.trigger.nativeElement.getBoundingClientRect().width);
        }
    }
    close(): void { this.open = false; }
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

    reset(): void { this.selectedValuesChange.emit([...this.defaultValues]); }

    @HostListener('document:keydown.escape')
    onEscape(): void { this.open = false; }
}
