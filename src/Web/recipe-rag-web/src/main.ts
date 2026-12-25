import { HttpClient, HttpErrorResponse, provideHttpClient } from '@angular/common/http';
import { bootstrapApplication } from '@angular/platform-browser';
import { Component, OnInit, inject } from '@angular/core';
import { FormsModule } from '@angular/forms';

const API_BASE_URL = '/api/v1';

interface Recipe {
  id: string;
  name: string;
  cuisine: string;
  description: string;
  prepMinutes: number;
  cookMinutes: number;
  servings: number;
  ingredients: string[];
  instructions: string[];
  sourceName: string;
  sourceUrl: string | null;
}

interface RecipePage {
  items: Recipe[];
  totalItems: number;
}

interface SearchParameters {
  searchQuery: string;
  category: string;
  limit: number;
  language: string;
  needsClarification: boolean;
  clarifyingQuestion: string | null;
}

interface WikibooksPage {
  pageId: number;
  title: string;
  snippet: string;
  sourceUrl: string;
  wikitext: string;
  contentTruncated: boolean;
}

interface RecipeSearchResponse {
  parameters: SearchParameters;
  results: WikibooksPage[];
}

interface ReviewItem {
  recipe: Recipe;
  reviewStatus: string;
  canonicalSourceUrl: string;
  licenseInfo: string | null;
  parserName: string;
  retrievedAt: string;
}

@Component({
  selector: 'app-root',
  standalone: true,
  imports: [FormsModule],
  template: `
    <header class="topbar">
      <a class="brand" href="/" aria-label="RecipeRag home"><span class="brand-mark">R</span> RecipeRag</a>
      <span class="topbar-note">A small, thoughtful recipe collection</span>
    </header>

    <main class="layout">
      <section class="intro">
        <p class="eyebrow">THE RECIPE COLLECTION</p>
        <h1>Good food starts<br>with a good idea.</h1>
        <p class="intro-copy">Browse reliable dishes, see what you’ll need, and follow each recipe step by step.</p>
      </section>

      <section class="chat-panel" aria-labelledby="chat-heading">
        <div class="chat-title"><p class="eyebrow">WIKIBOOKS COOKBOOK SEARCH</p><h2 id="chat-heading">What recipe are you looking for?</h2><p>Describe a dish or ingredient. Matching Wikibooks pages are fetched for the recipe import workflow.</p></div>
        <form class="chat-form" (ngSubmit)="askChat()">
          <input name="question" [(ngModel)]="question" maxlength="500" placeholder="e.g. What can I make with mushrooms and garlic?" aria-label="Your recipe question" required>
          <button type="submit" [disabled]="chatLoading || !question.trim()">{{ chatLoading ? 'Searching…' : 'Ask' }} <span aria-hidden="true">→</span></button>
        </form>
        @if (chatError) { <p class="chat-error" role="alert">{{ chatError }}</p> }
        @if (chatResult; as result) {
          <div class="chat-answer" aria-live="polite">
            @if (result.parameters.needsClarification) {
              <p>{{ result.parameters.clarifyingQuestion }}</p>
            } @else {
              <p>Search: <strong>{{ result.parameters.searchQuery }}</strong> · {{ result.results.length }} page(s) found</p>
              @if (result.results.length === 0) { <span class="not-found-label">No Wikibooks recipe pages matched. Try different keywords.</span> }
              <div class="citations"><span class="citation-label">WIKIBOOKS RESULTS</span>
                @for (page of result.results; track page.pageId) {
                  <span class="citation"><a [href]="page.sourceUrl" target="_blank" rel="noopener">{{ page.title }} - Open source</a><br>{{ page.snippet }}
                    <button class="import-button" type="button" (click)="importWikibooks(page)" [disabled]="!authenticated || importingPageId === page.pageId">{{ importingPageId === page.pageId ? 'Sending…' : 'Send to review' }}</button>
                  </span>
                }
              </div>
            }
          </div>
        }
        <div class="ingestion-controls">
          @if (!authenticated) {
            <form class="login-form" (ngSubmit)="login()">
              <label>Operator <input name="username" [(ngModel)]="authUsername" autocomplete="username" aria-label="Operator username" required></label>
              <label>Password <input name="password" type="password" [(ngModel)]="authPassword" autocomplete="current-password" aria-label="Operator password" required></label>
              <button class="review-load" type="submit" [disabled]="authLoading">{{ authLoading ? 'Signing in…' : 'Sign in' }}</button>
            </form>
          } @else {
            <span>Signed in as {{ authUsername }}</span>
            <button class="review-load" type="button" (click)="logout()">Sign out</button>
          }
          @if (authMessage) { <span class="import-message" aria-live="polite">{{ authMessage }}</span> }
          @if (importMessage) { <span class="import-message" aria-live="polite">{{ importMessage }}</span> }
        </div>
      </section>

      <section class="review-panel" aria-labelledby="review-heading">
        <div class="review-heading">
          <div><p class="eyebrow">CONTENT OPERATIONS</p><h2 id="review-heading">Review queue <span class="count">{{ reviewItems.length }}</span></h2></div>
          <button class="review-load" type="button" (click)="loadReviews()" [disabled]="!authenticated || reviewLoading">{{ reviewLoading ? 'Loading…' : 'Load pending imports' }}</button>
        </div>
        @if (reviewError) { <p class="notice error" role="alert">{{ reviewError }}</p> }
        @if (reviewMessage) { <p class="review-message" aria-live="polite">{{ reviewMessage }}</p> }
        @if (!reviewLoading && !reviewError && reviewsLoaded && reviewItems.length === 0) { <p class="notice">No recipes are waiting for review.</p> }
        <div class="review-grid">
          @for (item of reviewItems; track item.recipe.id) {
            <article class="review-card">
              <div class="review-card-top"><div><p class="eyebrow">{{ item.recipe.cuisine }} · {{ item.recipe.sourceName }}</p><h3>{{ item.recipe.name }}</h3></div><span class="review-status">{{ item.reviewStatus }}</span></div>
              <p class="review-description">{{ item.recipe.description }}</p>
              <div class="review-columns"><div><strong>Ingredients</strong><ul>@for (ingredient of item.recipe.ingredients; track $index) { <li>{{ ingredient }}</li> }</ul></div><div><strong>Method</strong><ol>@for (step of item.recipe.instructions; track $index) { <li>{{ step }}</li> }</ol></div></div>
              <div class="review-actions"><a [href]="item.recipe.sourceUrl" target="_blank" rel="noopener">Open source</a><button type="button" class="approve-button" (click)="reviewAction(item, 'approve')" [disabled]="reviewingId === item.recipe.id">Approve</button><button type="button" class="reject-button" (click)="reviewAction(item, 'reject')" [disabled]="reviewingId === item.recipe.id">Reject</button></div>
            </article>
          }
        </div>
      </section>

      <section class="catalog" aria-label="Recipe catalog">
        <div class="catalog-heading">
          <div><p class="eyebrow">FIND YOUR NEXT MEAL</p><h2>Recipes <span class="count">{{ totalItems }}</span></h2></div>
          <label class="search"><span aria-hidden="true">⌕</span><input [(ngModel)]="search" (ngModelChange)="loadRecipes()" placeholder="Search recipes or ingredients" aria-label="Search recipes"></label>
        </div>

        @if (loading) { <p class="notice">Loading recipes…</p> }
        @if (error) { <p class="notice error" role="alert">{{ error }}</p> }
        @if (!loading && !error && recipes.length === 0) { <p class="notice">No recipes found. Try another search.</p> }

        <div class="recipe-grid">
          @for (recipe of recipes; track recipe.id) {
            <article class="recipe-card" [class.selected]="selected?.id === recipe.id">
              <button class="card-button" (click)="selectRecipe(recipe)" [attr.aria-label]="'View ' + recipe.name">
                <div class="card-art" [class]="artClass(recipe.cuisine)"><span>{{ cuisineIcon(recipe.cuisine) }}</span><small>{{ recipe.cuisine }}</small></div>
                <div class="card-content"><div class="card-meta">{{ recipe.prepMinutes + recipe.cookMinutes }} MIN <span>·</span> {{ recipe.servings }} SERVINGS</div><h3>{{ recipe.name }}</h3><p>{{ recipe.description }}</p><span class="view-link">View recipe <span aria-hidden="true">→</span></span></div>
              </button>
            </article>
          }
        </div>
      </section>

      @if (selected; as recipe) {
        <div class="overlay" (click)="selected = null" (keydown.escape)="selected = null" role="presentation">
          <section class="detail" role="dialog" aria-modal="true" [attr.aria-label]="recipe.name" (click)="$event.stopPropagation()">
            <button class="close" (click)="selected = null" aria-label="Close recipe details">×</button>
            <p class="eyebrow">{{ recipe.cuisine }} · {{ recipe.prepMinutes + recipe.cookMinutes }} MINUTES</p>
            <h2>{{ recipe.name }}</h2><p class="detail-description">{{ recipe.description }}</p>
            <div class="detail-columns">
              <div><h3>Ingredients <span>({{ recipe.servings }} servings)</span></h3><ul>@for (ingredient of recipe.ingredients; track $index) { <li>{{ ingredient }}</li> }</ul></div>
              <div><h3>Method</h3><ol>@for (step of recipe.instructions; track $index) { <li>{{ step }}</li> }</ol></div>
            </div>
            <footer class="source">Source: {{ recipe.sourceName }} @if (recipe.sourceUrl) { · <a [href]="recipe.sourceUrl" target="_blank" rel="noopener">Open source ↗</a> }</footer>
          </section>
        </div>
      }
    </main>
    <footer class="page-footer">RECIPE RAG <span>·</span> PHASE 2 — GROUNDED RECIPE SEARCH</footer>
  `
})
class AppComponent implements OnInit {
  private readonly http = inject(HttpClient);
  recipes: Recipe[] = [];
  selected: Recipe | null = null;
  search = '';
  question = '';
  chatResult: RecipeSearchResponse | null = null;
  chatError = '';
  chatLoading = false;
  authenticated = false;
  authUsername = '';
  authPassword = '';
  authLoading = false;
  authMessage = '';
  importingPageId: number | null = null;
  importMessage = '';
  reviewItems: ReviewItem[] = [];
  reviewLoading = false;
  reviewsLoaded = false;
  reviewError = '';
  reviewMessage = '';
  reviewingId: string | null = null;
  totalItems = 0;
  loading = true;
  error = '';
  private searchTimer: ReturnType<typeof setTimeout> | undefined;

  ngOnInit(): void { this.loadRecipes(); this.checkSession(); }

  askChat(): void {
    const question = this.question.trim();
    if (!question || this.chatLoading) return;
    this.chatLoading = true;
    this.chatError = '';
    this.chatResult = null;
    this.http.post<RecipeSearchResponse>(`${API_BASE_URL}/recipes/search`, { query: question }).subscribe({
      next: result => { this.chatResult = result; this.chatLoading = false; },
      error: (error: HttpErrorResponse) => {
        this.chatError = error.error?.detail ?? 'Could not reach recipe search. Check that the API service is running.';
        this.chatLoading = false;
      }
    });
  }

  importWikibooks(page: WikibooksPage): void {
    if (!this.authenticated || this.importingPageId !== null) return;
    this.importingPageId = page.pageId;
    this.importMessage = '';
    this.http.post(`${API_BASE_URL}/ingestion/import-wikibooks`, { pageId: page.pageId }).subscribe({
      next: () => { this.importMessage = `${page.title} sent to review.`; this.importingPageId = null; if (this.reviewsLoaded) this.loadReviews(); },
      error: (error: HttpErrorResponse) => {
        this.importMessage = error.error?.detail ?? 'Could not send this page to review.';
        this.importingPageId = null;
      }
    });
  }

  loadReviews(): void {
    if (!this.authenticated || this.reviewLoading) return;
    this.reviewLoading = true;
    this.reviewError = '';
    this.reviewMessage = '';
    this.http.get<ReviewItem[]>(`${API_BASE_URL}/ingestion/review`).subscribe({
      next: items => { this.reviewItems = items; this.reviewsLoaded = true; this.reviewLoading = false; },
      error: (error: HttpErrorResponse) => { this.reviewError = error.error?.detail ?? 'Could not load the review queue.'; this.reviewLoading = false; }
    });
  }

  reviewAction(item: ReviewItem, action: 'approve' | 'reject'): void {
    if (!this.authenticated || this.reviewingId) return;
    this.reviewingId = item.recipe.id;
    this.reviewMessage = '';
    this.http.post(`${API_BASE_URL}/ingestion/review/${item.recipe.id}/${action}`, {}).subscribe({
      next: () => { this.reviewMessage = `${item.recipe.name} ${action === 'approve' ? 'approved' : 'rejected'}.`; this.reviewingId = null; this.loadReviews(); this.loadRecipes(); },
      error: (error: HttpErrorResponse) => { this.reviewMessage = error.error?.detail ?? `Could not ${action} this recipe.`; this.reviewingId = null; }
    });
  }

  checkSession(): void {
    this.http.get<{ authenticated: boolean; username: string }>(`${API_BASE_URL}/auth/me`).subscribe({
      next: session => { this.authenticated = session.authenticated; this.authUsername = session.username; },
      error: () => { this.authenticated = false; }
    });
  }

  login(): void {
    if (!this.authUsername.trim() || !this.authPassword || this.authLoading) return;
    this.authLoading = true;
    this.authMessage = '';
    this.http.post<{ username: string }>(`${API_BASE_URL}/auth/login`, { username: this.authUsername, password: this.authPassword }).subscribe({
      next: session => { this.authenticated = true; this.authUsername = session.username; this.authPassword = ''; this.authLoading = false; this.loadReviews(); },
      error: (error: HttpErrorResponse) => { this.authMessage = error.status === 401 ? 'Invalid operator credentials.' : error.error?.detail ?? 'Could not sign in.'; this.authLoading = false; }
    });
  }

  logout(): void {
    this.http.post(`${API_BASE_URL}/auth/logout`, {}).subscribe({
      next: () => { this.authenticated = false; this.reviewItems = []; this.reviewsLoaded = false; this.authMessage = ''; },
      error: () => { this.authMessage = 'Could not sign out.'; }
    });
  }

  loadRecipes(): void {
    if (this.searchTimer) clearTimeout(this.searchTimer);
    this.searchTimer = setTimeout(() => {
      this.loading = true;
      this.error = '';
      const params = this.search.trim() ? `?search=${encodeURIComponent(this.search.trim())}` : '';
      this.http.get<RecipePage>(`${API_BASE_URL}/recipes${params}`).subscribe({
        next: page => { this.recipes = page.items; this.totalItems = page.totalItems; this.loading = false; },
        error: () => { this.error = 'Could not connect to the recipe service. Make sure Docker Compose is running.'; this.loading = false; }
      });
    }, 180);
  }

  selectRecipe(recipe: Recipe): void { this.selected = recipe; }
  cuisineIcon(cuisine: string): string {
    const icons: Record<string, string> = { Italian: '🍝', French: '🍋', Spanish: '🥘', Greek: '🫒' };
    return icons[cuisine] ?? '🍲';
  }
  artClass(cuisine: string): string { return `art-${cuisine.toLowerCase().replace(/[^a-z0-9]/g, '-')}`; }
}

bootstrapApplication(AppComponent, { providers: [provideHttpClient()] }).catch(error => console.error(error));
