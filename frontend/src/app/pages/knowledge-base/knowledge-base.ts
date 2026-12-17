import { CommonModule } from '@angular/common';
import { HttpClient, HttpParams } from '@angular/common/http';
import { ChangeDetectorRef, Component, OnDestroy, OnInit, inject } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { marked } from 'marked';
import { Subject, catchError, debounceTime, distinctUntilChanged, forkJoin, map, merge, of, switchMap, takeUntil, tap, timeout } from 'rxjs';
import { environment } from '../../../environments/environment';
import { AuthService } from '../../core/auth/auth.service';

interface KnowledgeArticle {
    id: number;
    title: string;
    content: string;
    serviceId: number | null;
    tenantId: number;
    isSystemArticle: boolean;
    category: string;
    authorName: string;
    isPublished: boolean | null;
    createdAt: string;
    updatedAt: string;
}

interface KnowledgeImportDraft {
    title: string;
    content: string;
    category: string;
    fileName: string;
}

interface KnowledgeAttachment {
    id: string;
    articleId: number;
    fileName: string;
    contentType: string;
    sizeBytes: number;
    uploadedAt: string;
}

@Component({
    selector: 'app-knowledge-base',
    standalone: true,
    imports: [CommonModule, FormsModule],
    template: `
    <section class="page">
      <header class="heading">
        <div>
          <p class="eyebrow">Рабочее пространство / База знаний</p>
          <h1>База знаний</h1>
        </div>
        @if (isAdmin) {
          <div class="header-actions">
            <button class="secondary ghost" type="button" (click)="fileInput.click()"><span aria-hidden="true">⤓</span> Импорт из файла</button>
            <input #fileInput class="file-input" type="file" accept=".md,.txt,.docx" multiple (change)="importFiles($event)" />
            <button class="primary" type="button" (click)="startCreate()">＋ Новая статья</button>
          </div>
        }
      </header>

      @if (error) { <p class="message error">{{ error }}</p> }
      @if (notice) { <p class="message success">{{ notice }}</p> }

      <div class="kb-layout">
        <aside class="panel navigation">
          <label class="search">
            <span aria-hidden="true">⌕</span>
            <input [(ngModel)]="query" (ngModelChange)="onSearchChange()" placeholder="Поиск по названию или содержимому" aria-label="Поиск статей" />
          </label>

          <nav class="categories" aria-label="Категории статей">
            @for (category of categories; track category) {
              <button type="button" [class.active]="selectedCategory === category" (click)="selectCategory(category)">
                {{ category }}
                <span>
                  @if (listLoading) { ... } @else { {{ countByCategory(category) }} }
                </span>
              </button>
            }
          </nav>

          <div class="article-list">
            @if (listLoading) {
              <p class="loading-list">Загрузка списка...</p>
            } @else {
            @for (article of filteredArticles; track article.id) {
              <button type="button" class="article-row" [class.selected]="selectedArticleId === article.id" (click)="selectArticle(article)">
                <span class="article-name">
                  <strong>{{ article.title }}</strong>
                  @if (selectedCategory === 'Все') {
                    <small>{{ article.category || 'Без категории' }}</small>
                  }
                </span>
              </button>
            }
            @if (!filteredArticles.length) {
              <p class="empty">Статьи не найдены</p>
            }
            }
          </div>
        </aside>

        <main class="panel reader">
          @if (editorOpen) {
            <form class="editor" (ngSubmit)="saveArticle()">
              <header class="editor-head">
                <div>
                  <p class="eyebrow">{{ editingId ? 'Редактирование статьи' : 'Новая статья' }}</p>
                  <h2>{{ editingId ? 'Редактировать статью' : 'Создать статью' }}</h2>
                </div>
                <button class="quiet" type="button" (click)="closeEditor()">Отмена</button>
              </header>
              <label>Заголовок *<input name="title" [(ngModel)]="draft.title" required /></label>
              <label>Категория
                <select name="category" [(ngModel)]="draft.category">
                  @for (category of writableCategories; track category) { <option [value]="category">{{ category }}</option> }
                  <option value="Оборудование">Оборудование</option>
                </select>
              </label>
              <label>Текст статьи (Markdown или Rich Text)
                <textarea name="content" [(ngModel)]="draft.content" rows="18" required></textarea>
              </label>
              <div class="editor-actions">
                <button class="primary" type="submit" [disabled]="!draft.title.trim() || !draft.content.trim()">Сохранить</button>
                <button class="quiet" type="button" (click)="closeEditor()">Отмена</button>
              </div>
            </form>
          } @else if (articleLoading) {
            <div class="select-empty"><h2>Загрузка статьи...</h2></div>
          } @else if (selected) {
            <article>
              <header class="article-head">
                <div>
                  <h2>{{ selected.title }}</h2>
                </div>
                @if (isAdmin) {
                  <div class="article-actions">
                    <button class="secondary ghost" type="button" (click)="startEdit(selected)"><span aria-hidden="true">✎</span> Редактировать</button>
                    @if (!selected.isSystemArticle) {
                      <button class="danger" type="button" (click)="deleteArticle(selected)">Удалить</button>
                    }
                  </div>
                }
              </header>

              <p class="metadata">
                Категория: {{ selected.category || 'Без категории' }}
                <span aria-hidden="true">•</span>
                Обновлено: {{ formatDate(selected.updatedAt) }}
                <span aria-hidden="true">•</span>
                Автор: {{ selected.authorName || (selected.isSystemArticle ? 'Система' : 'Администратор') }}
              </p>

              <div class="article-content" [innerHTML]="renderContent(selected.content)"></div>

              <section class="attachments">
                <div class="attachments-head">
                  <h3>Прикреплённые файлы ({{ attachments.length }})</h3>
                  @if (isAdmin) {
                    <label class="attach-button"><span aria-hidden="true">＋</span> Прикрепить файл
                      <input type="file" accept=".pdf,.docx,.xlsx" (change)="uploadAttachment($event)" />
                    </label>
                  }
                </div>
                @for (attachment of attachments; track attachment.id) {
                  <div class="attachment-row">
                    <button type="button" (click)="downloadAttachment(attachment)">↧ {{ attachment.fileName }}</button>
                    @if (isAdmin) { <button type="button" class="attachment-delete" (click)="deleteAttachment(attachment)">Удалить</button> }
                  </div>
                }
                @if (!attachments.length) { <p class="attachments-empty">Файлы не прикреплены</p> }
              </section>
            </article>
          } @else {
            <div class="select-empty">
              <span aria-hidden="true">i</span>
              <h2>Выберите статью</h2>
              <p>Содержимое и прикрепленные файлы появятся здесь.</p>
            </div>
          }
        </main>
      </div>
    </section>
  `,
    styles: [`
      :host { display: block; color: #202734; }
      .page { max-width: 1500px; margin: auto; padding: 26px 28px 38px; }
      .heading { display: flex; align-items: center; justify-content: space-between; gap: 16px; margin-bottom: 20px; }
      h1 { margin: 0; font-size: 24px; } h2 { margin: 0; font-size: 18px; }
      .eyebrow { margin: 0 0 5px; color: #8993a1; font-size: 10px; }
      .header-actions,.article-actions,.editor-actions { display: flex; gap: 8px; align-items: center; }
      .file-input { display: none; }
      button,input,select,textarea { font: inherit; }
      .primary,.secondary,.danger,.quiet { min-height: 36px; padding: 0 12px; border-radius: 5px; cursor: pointer; font-size: 11px; font-weight: 650; }
      .primary { border: 0; background: #2563eb; color: #fff; } .secondary { border: 1px solid #dce3eb; background: #fff; color: #465264; }
      .secondary.ghost { border-color: transparent; background: transparent; color: #526070; } .secondary.ghost:hover { background: #f3f5f8; }
      .danger { border: 1px solid #f1d2d2; background: #fff5f5; color: #b83d3d; } .quiet { border: 0; background: #f2f4f7; color: #526070; }
      .message { margin: 0 0 12px; padding: 9px 12px; border-radius: 5px; font-size: 11px; } .error { background: #fff1f1; color: #b73a3a; } .success { background: #eef8f2; color: #287253; }
      .panel { min-width: 0; border: 1px solid #e2e7ed; border-radius: 8px; background: #fff; }
      .kb-layout { display: grid; grid-template-columns: minmax(280px, 350px) minmax(0, 1fr); gap: 15px; align-items: start; }
      .navigation { overflow: hidden; }
      .search { height: 58px; display: flex; align-items: center; gap: 8px; padding: 12px 14px; border-bottom: 1px solid #edf0f4; color: #8792a0; }
      .search input { width: 100%; height: 34px; padding: 0 9px; border: 1px solid #dde4ec; border-radius: 5px; font-size: 11px; }
      .categories { display: flex; flex-wrap: wrap; gap: 6px; padding: 9px 12px; border-bottom: 1px solid #edf0f4; }
      .categories button { min-height: 28px; display: inline-flex; align-items: center; gap: 5px; padding: 0 8px; border: 1px solid transparent; border-radius: 999px; background: #f6f7f9; color: #5d6877; cursor: pointer; font-size: 10px; }
      .categories button.active { border-bottom: 2px solid #3478d4; border-radius: 999px 999px 4px 4px; background: #f8fafc; color: #255eb3; font-weight: 700; } .categories button span { color: #98a2af; }
      .article-list { max-height: 64vh; overflow: auto; }
      .article-row { width: 100%; min-height: 64px; display: flex; align-items: center; padding: 10px 12px; border: 0; border-bottom: 1px solid #f0f2f5; background: #fff; text-align: left; cursor: pointer; }
      .article-row:hover,.article-row.selected { background: #f5f8fc; } .article-row.selected { box-shadow: inset 3px 0 #3478d4; }
      .article-name { width: 100%; min-width: 0; } .article-name strong,.article-name small { display: block; }
      .article-name strong { color: #394352; font-size: 11px; line-height: 1.35; display: -webkit-box; -webkit-line-clamp: 2; -webkit-box-orient: vertical; overflow: hidden; }
      .article-name small { margin-top: 4px; color: #929baa; font-size: 9px; }
      .reader { min-height: 620px; } .reader article { padding: 20px 24px 28px; }
      .article-head,.editor-head { display: flex; align-items: flex-start; justify-content: space-between; gap: 12px; padding-bottom: 15px; border-bottom: 1px solid #edf0f4; }
      .metadata { display: flex; flex-wrap: wrap; gap: 6px; margin: 12px 0 18px; color: #64748b; font-size: 10px; line-height: 1.5; }
      .article-content { color: #394352; font-size: 13px; line-height: 1.65; } .article-content h2 { margin: 16px 0 8px; } .article-content h3 { margin: 14px 0 6px; } .article-content h4 { margin: 12px 0 6px; }
      .article-content p { margin: 8px 0; } .article-content ul,.article-content ol { padding-left: 22px; } .article-content strong { color: #252c36; }
      .article-content blockquote { margin: 10px 0; padding: 8px 12px; border-left: 3px solid #a9b7c8; background: #f7f9fb; color: #566171; }
      .article-content hr { border: 0; border-top: 1px solid #dde4ec; }
      .article-content a { color: #2563eb; text-decoration: underline; }
      .article-content code { padding: 2px 4px; border-radius: 4px; background: #f1f3f6; font-family: Consolas, monospace; font-size: 12px; }
      .article-content pre { overflow-x: auto; padding: 12px; border-radius: 6px; background: #202733; color: #edf2f7; }
      .article-content pre code { padding: 0; background: transparent; color: inherit; }
      .article-content table { width: 100%; margin: 12px 0; border-collapse: collapse; }
      .article-content th,.article-content td { padding: 8px 10px; border: 1px solid #dfe5ec; text-align: left; vertical-align: top; }
      .article-content th { background: #f3f6f9; font-weight: 700; }
      .attachments { margin-top: 18px; padding-top: 10px; border-top: 1px solid #edf0f4; } .attachments h3 { margin: 0; font-size: 12px; }
      .attachments-head { display: flex; align-items: center; justify-content: space-between; gap: 8px; }
      .attach-button { position: relative; min-height: 30px; display: inline-flex; align-items: center; gap: 4px; padding: 0 9px; border: 1px solid transparent; border-radius: 5px; color: #526070; cursor: pointer; font-size: 10px; }
      .attach-button:hover { background: #f3f5f8; }
      .attach-button input { position: absolute; width: 1px; height: 1px; opacity: 0; }
      .attachment-row { display: flex; align-items: center; justify-content: space-between; gap: 8px; padding: 7px 0; border-bottom: 1px solid #f0f2f5; }
      .attachment-row button { border: 0; background: transparent; color: #2864bf; cursor: pointer; font-size: 10px; }
      .attachment-row .attachment-delete { color: #b83d3d; }
      .attachments-empty { margin: 8px 0 0; color: #929baa; font-size: 10px; }
      .loading-list { margin: 18px 12px; color: #929baa; font-size: 10px; text-align: center; }
      .empty { margin: 18px 12px; color: #929baa; font-size: 10px; text-align: center; }
      .select-empty { min-height: 620px; display: grid; place-content: center; justify-items: center; text-align: center; } .select-empty span { width: 40px; height: 40px; display: grid; place-items: center; border-radius: 50%; background: #eef4ff; color: #3475d1; font-weight: 700; }
      .select-empty h2 { margin: 14px 0 5px; font-size: 15px; } .select-empty p { margin: 0; color: #929baa; font-size: 10px; }
      .editor { padding: 20px 24px; } .editor label { display: grid; gap: 7px; margin-top: 14px; color: #626d7b; font-size: 10px; }
      .editor input,.editor select,.editor textarea { width: 100%; box-sizing: border-box; border: 1px solid #dde4ec; border-radius: 5px; background: #fff; color: #303947; font-size: 12px; }
      .editor input,.editor select { height: 38px; padding: 0 10px; } .editor textarea { padding: 10px; resize: vertical; } .editor-actions { margin-top: 14px; }
      @media (max-width: 900px) { .kb-layout { grid-template-columns: 1fr; } .article-list { max-height: 280px; } .reader,.select-empty { min-height: 480px; } .metadata { flex-wrap: wrap; } }
    `]
})
export class KnowledgeBaseComponent implements OnInit, OnDestroy {
    private readonly http = inject(HttpClient);
    private readonly auth = inject(AuthService);
    private readonly cdr = inject(ChangeDetectorRef);
    private readonly baseUrl = environment.apiBaseUrl;
    private readonly search$ = new Subject<string>();
    private readonly reload$ = new Subject<void>();
    private readonly selectArticle$ = new Subject<KnowledgeArticle>();
    private readonly destroy$ = new Subject<void>();

    articles: KnowledgeArticle[] = [];
    selected: KnowledgeArticle | null = null;
    selectedArticleId: number | null = null;
    articleLoading = false;
    listLoading = true;
    query = '';
    selectedCategory = 'Все';
    error = '';
    notice = '';
    editorOpen = false;
    editingId: number | null = null;
    draft = { title: '', category: 'Инструкции по системе', content: '' };
    attachments: KnowledgeAttachment[] = [];
    private importDrafts: KnowledgeImportDraft[] = [];

    readonly categories = ['Все', 'Инструкции по системе', 'Регламенты ТП', 'Оборудование'];
    readonly writableCategories = ['Инструкции по системе', 'Регламенты ТП', 'Оборудование'];

    get isAdmin(): boolean { return this.auth.isKnowledgeBaseAdmin(); }

    ngOnInit(): void {
        merge(
            this.reload$.pipe(map(() => this.query)),
            this.search$.pipe(debounceTime(250), distinctUntilChanged())
        ).pipe(
            tap(() => {
                this.listLoading = true;
                this.cdr.markForCheck();
            }),
            switchMap(search => {
                const params = search.trim() ? new HttpParams().set('search', search.trim()) : undefined;
                return this.http.get<KnowledgeArticle[]>(`${this.baseUrl}/knowledge-base`, { params }).pipe(
                    catchError(() => {
                        this.error = search.trim() ? 'Не удалось выполнить поиск статей' : 'Не удалось загрузить базу знаний';
                        this.cdr.markForCheck();
                        return of(this.articles);
                    }),
                    takeUntil(this.destroy$)
                );
            }),
            takeUntil(this.destroy$)
        ).subscribe(articles => {
            this.listLoading = false;
            this.applyArticles(articles);
            this.cdr.markForCheck();
        });

        this.selectArticle$.pipe(
            switchMap(article => {
                this.selectedArticleId = article.id;
                this.articleLoading = true;
                this.cdr.markForCheck();
                return forkJoin({
                    article: this.http.get<KnowledgeArticle>(`${this.baseUrl}/knowledge-base/${article.id}`).pipe(
                        timeout(10000),
                        catchError(() => of(article)),
                        takeUntil(this.destroy$)
                    ),
                    attachments: this.http.get<KnowledgeAttachment[]>(`${this.baseUrl}/knowledge-base/${article.id}/attachments`).pipe(
                        timeout(10000),
                        catchError(() => of([] as KnowledgeAttachment[])),
                        takeUntil(this.destroy$)
                    ),
                }).pipe(
                    map(result => ({ requestedId: article.id, ...result })),
                    takeUntil(this.destroy$)
                );
            }),
            takeUntil(this.destroy$)
        ).subscribe(({ requestedId, article, attachments }) => {
            if (this.selectedArticleId !== requestedId) return;
            this.selected = article;
            this.attachments = attachments;
            this.articleLoading = false;
            this.cdr.markForCheck();
        });

        this.loadArticles();
    }

    ngOnDestroy(): void {
        this.destroy$.next();
        this.destroy$.complete();
    }

    loadArticles(): void {
        this.error = '';
        this.cdr.markForCheck();
        this.reload$.next();
    }

    private applyArticles(articles: KnowledgeArticle[]): void {
        const seen = new Set<string>();
        this.articles = articles.filter(article => {
            const key = article.isSystemArticle
                ? `system:${article.title.trim().toLocaleLowerCase()}`
                : `article:${article.id}`;
            if (seen.has(key)) return false;
            seen.add(key);
            return true;
        });
        if (this.editorOpen) return;

        const visible = this.getFilteredArticles(articles);
        const selectedId = this.selectedArticleId;
        const next = selectedId
            ? visible.find(article => article.id === selectedId) ?? visible[0] ?? null
            : visible[0] ?? null;

        if (!next) {
            this.selected = null;
            this.selectedArticleId = null;
            this.attachments = [];
            this.articleLoading = false;
            return;
        }

        if (this.selectedArticleId === next.id) return;

        this.openArticle(next);
    }

    private getFilteredArticles(articles: KnowledgeArticle[]): KnowledgeArticle[] {
        const term = this.query.trim().toLocaleLowerCase();
        return articles.filter(article => {
            const category = article.category || 'Инструкции по системе';
            const categoryMatch = this.selectedCategory === 'Все' || category === this.selectedCategory;
            const textMatch = !term || article.title.toLocaleLowerCase().includes(term) || article.content.toLocaleLowerCase().includes(term);
            return categoryMatch && textMatch;
        });
    }

    onSearchChange(): void { this.search$.next(this.query); }

    selectCategory(category: string): void {
        this.selectedCategory = category;
        const visible = this.getFilteredArticles(this.articles);

        if (!visible.length) {
            this.selected = null;
            this.selectedArticleId = null;
            this.attachments = [];
            this.articleLoading = false;
            this.cdr.markForCheck();
            return;
        }

        if (!visible.some(article => article.id === this.selectedArticleId)) {
            this.openArticle(visible[0]);
        } else {
            this.cdr.markForCheck();
        }
    }

    countByCategory(category: string): number {
        if (category === 'Все') return this.articles.length;
        return this.articles.filter(article => (article.category || 'Инструкции по системе') === category).length;
    }

    get filteredArticles(): KnowledgeArticle[] {
        return this.getFilteredArticles(this.articles);
    }

    private openArticle(article: KnowledgeArticle): void {
        if (this.selectedArticleId === article.id &&
            (this.selected?.id === article.id || this.articleLoading)) {
            return;
        }

        this.editorOpen = false;
        this.selectedArticleId = article.id;
        this.selected = null;
        this.attachments = [];
        this.articleLoading = true;
        this.error = '';
        this.cdr.markForCheck();
        this.selectArticle$.next(article);
    }

    selectArticle(article: KnowledgeArticle): void {
        this.openArticle(article);
    }

    loadAttachments(articleId: number): void {
        this.http.get<KnowledgeAttachment[]>(`${this.baseUrl}/knowledge-base/${articleId}/attachments`).pipe(
            takeUntil(this.destroy$)
        ).subscribe({
            next: attachments => {
                if (this.selectedArticleId === articleId) {
                    this.attachments = attachments;
                    this.cdr.markForCheck();
                }
            },
            error: () => {
                if (this.selectedArticleId === articleId) {
                    this.attachments = [];
                    this.cdr.markForCheck();
                }
            }
        });
    }

    startCreate(): void {
        this.editingId = null;
        this.draft = { title: '', category: 'Инструкции по системе', content: '' };
        this.editorOpen = true;
    }

    startEdit(article: KnowledgeArticle): void {
        this.editingId = article.id;
        this.draft = { title: article.title, category: article.category || 'Инструкции по системе', content: article.content };
        this.editorOpen = true;
    }

    closeEditor(): void { this.editorOpen = false; this.editingId = null; }

    saveArticle(): void {
        const body = {
            title: this.draft.title.trim(),
            content: this.draft.content,
            serviceId: null,
            isPublished: true,
            category: this.draft.category,
            isSystemArticle: false
        };

        const request$ = this.editingId
            ? this.http.put<KnowledgeArticle>(`${this.baseUrl}/knowledge-base/${this.editingId}`, body)
            : this.http.post<KnowledgeArticle>(`${this.baseUrl}/knowledge-base`, body);

        request$.pipe(takeUntil(this.destroy$)).subscribe({
            next: saved => {
                this.notice = this.editingId ? 'Статья обновлена' : 'Статья создана';
                this.editorOpen = false;
                this.editingId = null;
                this.selectedArticleId = saved.id;
                this.selected = saved;
                this.articleLoading = false;
                this.loadAttachments(saved.id);
                this.loadArticles();
                this.cdr.markForCheck();
                if (this.importDrafts.length) {
                    const next = this.importDrafts.shift();
                    if (next) {
                        this.draft = { title: next.title, category: next.category, content: next.content };
                        this.editorOpen = true;
                        this.notice = `Черновик «${next.fileName}»: осталось сохранить ${this.importDrafts.length + 1}`;
                    }
                }
            },
            error: () => {
                this.error = 'Не удалось сохранить статью';
                this.cdr.markForCheck();
            }
        });
    }

    deleteArticle(article: KnowledgeArticle): void {
        if (!window.confirm(`Удалить статью «${article.title}»?`)) return;
        this.http.delete(`${this.baseUrl}/knowledge-base/${article.id}`).pipe(
            takeUntil(this.destroy$)
        ).subscribe({
            next: () => {
                this.notice = 'Статья удалена';
                this.selected = null;
                this.selectedArticleId = null;
                this.attachments = [];
                this.articleLoading = false;
                this.loadArticles();
                this.cdr.markForCheck();
            },
            error: () => {
                this.error = 'Встроенную статью нельзя удалить';
                this.cdr.markForCheck();
            }
        });
    }

    importFiles(event: Event): void {
        const input = event.target as HTMLInputElement;
        const files = Array.from(input.files ?? []);
        input.value = '';
        if (!files.length) return;
        if (files.length > 10) {
            this.error = 'Можно импортировать не более 10 файлов';
            return;
        }
        if (files.some(file => file.size <= 0 || file.size > 10 * 1024 * 1024)) {
            this.error = 'Каждый файл должен быть меньше или равен 10 МБ';
            return;
        }

        const form = new FormData();
        for (const file of files) form.append('files', file, file.name);
        form.append('category', 'Инструкции по системе');

        this.http.post<KnowledgeArticle[]>(`${this.baseUrl}/knowledge-base/import`, form).pipe(
            takeUntil(this.destroy$)
        ).subscribe({
            next: imported => {
                this.error = '';
                const first = imported[0] ?? null;
                this.selectedArticleId = first?.id ?? null;
                this.selected = first;
                this.articleLoading = false;
                this.attachments = [];
                if (first) this.loadAttachments(first.id);
                this.loadArticles();
                this.notice = `Импортировано статей: ${imported.length}`;
                this.cdr.markForCheck();
            },
            error: (response) => {
                this.error = response.error?.message || 'Не удалось импортировать файлы';
                this.cdr.markForCheck();
            }
        });
    }

    uploadAttachment(event: Event): void {
        const input = event.target as HTMLInputElement;
        const file = input.files?.[0];
        input.value = '';
        if (!file || !this.selected) return;
        if (file.size <= 0 || file.size > 10 * 1024 * 1024) {
            this.error = 'Размер вложения должен быть от 1 байта до 10 МБ';
            return;
        }

        const extension = file.name.split('.').pop()?.toLocaleLowerCase();
        if (!['pdf', 'docx', 'xlsx'].includes(extension || '')) {
            this.error = 'Для вложения доступны форматы PDF, DOCX и XLSX';
            return;
        }

        const form = new FormData();
        form.append('file', file, file.name);
        this.http.post<KnowledgeAttachment>(`${this.baseUrl}/knowledge-base/${this.selected.id}/attachments`, form).pipe(
            takeUntil(this.destroy$)
        ).subscribe({
            next: () => {
                this.notice = 'Файл прикреплён';
                if (this.selected) this.loadAttachments(this.selected.id);
                this.cdr.markForCheck();
            },
            error: (response) => {
                this.error = response.error?.message || 'Не удалось прикрепить файл';
                this.cdr.markForCheck();
            }
        });
    }

    downloadAttachment(attachment: KnowledgeAttachment): void {
        this.http.get(`${this.baseUrl}/knowledge-base/${attachment.articleId}/attachments/${attachment.id}`, {
            responseType: 'blob'
        }).pipe(takeUntil(this.destroy$)).subscribe({
            next: blob => {
                const url = URL.createObjectURL(blob);
                const anchor = document.createElement('a');
                anchor.href = url;
                anchor.download = attachment.fileName;
                anchor.click();
                URL.revokeObjectURL(url);
                this.cdr.markForCheck();
            },
            error: () => {
                this.error = 'Не удалось скачать вложение';
                this.cdr.markForCheck();
            }
        });
    }

    deleteAttachment(attachment: KnowledgeAttachment): void {
        if (!window.confirm(`Удалить вложение «${attachment.fileName}»?`)) return;
        this.http.delete(`${this.baseUrl}/knowledge-base/${attachment.articleId}/attachments/${attachment.id}`).pipe(
            takeUntil(this.destroy$)
        ).subscribe({
            next: () => {
                this.notice = 'Вложение удалено';
                this.loadAttachments(attachment.articleId);
                this.cdr.markForCheck();
            },
            error: () => {
                this.error = 'Не удалось удалить вложение';
                this.cdr.markForCheck();
            }
        });
    }

    formatDate(value: string): string {
        const date = new Date(value);
        return Number.isNaN(date.getTime()) ? '—' : date.toLocaleDateString('ru-RU');
    }

    renderContent(content: string): string {
        if (!content) return '';
        if (/^\s*<(p|div|h[1-6]|pre|ul|ol|table|blockquote|article|section|header|footer|main|nav|aside|hr|figure)\b/i.test(content)) {
            return content;
        }

        return marked.parse(content, {
            async: false,
            gfm: true,
            breaks: false
        });
    }

    private escapePlainTextToHtml(text: string): string {
        const escaped = text
            .replace(/&/g, '&amp;')
            .replace(/</g, '&lt;')
            .replace(/>/g, '&gt;');
        return this.renderContent(escaped);
    }
}
