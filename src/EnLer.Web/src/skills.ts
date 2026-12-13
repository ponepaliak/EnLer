import { Component, Input, signal } from "@angular/core";
import { DatePipe } from "@angular/common";
import { FormsModule } from "@angular/forms";

interface Profile {
  wordId: number;
  skill: string;
  attempts: number;
  independent: number;
  hints: number;
  last: string;
  priority: number;
}

@Component({
  selector: "skill-report",
  imports: [FormsModule, DatePipe],
  template: `
    <article>
      <h2>Що потренувати</h2>
      <p>Вищий пріоритет означає більше труднощів або довшу перерву. У навчанні ввімкни «Спочатку слабкі слова» для потрібної навички.</p>
      <div class="settings">
        <label>Навичка<select [(ngModel)]="skill" (ngModelChange)="limit = 6">
          <option value="">Усі навички</option>
          @for (key of keys; track key) {
            <option [value]="key">{{ names[key] }}</option>
          }
        </select></label>
        <label>Група<select [(ngModel)]="group" (ngModelChange)="limit = 6">
          <option [ngValue]="0">Усі групи</option>
          @for (g of groups; track g.id) {
            <option [ngValue]="g.id">{{ g.name }}</option>
          }
        </select></label>
        <label>Пошук слова<input [(ngModel)]="query" (ngModelChange)="limit = 6" /></label>
      </div>
      @if (failed()) {
        <button (click)="load()">Повторити завантаження</button>
      } @else if (rows() === null) {
        <p>Завантаження…</p>
      } @else {
        @let list = filtered;
        @for (r of list.slice(0, limit); track r.wordId + r.skill) {
          <div class="result">
            <div><strong>{{ r.word.term }}</strong> · {{ names[r.skill] }}
              <div>{{ r.word.translation }} · {{ r.groupName }}</div>
              <small>Самостійно {{ r.independent }} з {{ r.attempts }} · Підказок {{ r.hints }} · Остання спроба {{ r.last | date:'dd.MM.yyyy' }}</small>
            </div>
            <div>Пріоритет {{ r.priority }}/100
              <div class="track"><div class="fill" [style.width.%]="r.priority"></div></div>
            </div>
          </div>
        } @empty {
          <p>Для цього вибору ще немає оцінених спроб.</p>
        }
        @if (list.length > limit) {
          <button class="softChoice" (click)="limit = limit + 12">Показати ще ({{ list.length - limit }})</button>
        }
        <details><summary>Як рахуються показники?</summary>
          <p>Самостійний успіх — «Добре», «Легко» або правильна відповідь без підказки. Новіші спроби важать більше. Підказка зменшує внесок успіху. Навички без оцінок мають стартовий пріоритет 50 і тут не показані.</p>
          <p>Після оскарження враховується результат за словником або самоперевірка речення. Без оцінки виразу спробу пропускаємо.</p>
        </details>
      }
    </article>
  `,
  styles: `
    :host { display:block; margin-bottom: 18px }
    .result { display:flex; flex-wrap:wrap; justify-content:space-between; gap:10px; padding:14px 0; border-top:1px solid #dae5e0; overflow-wrap:anywhere }
    .result > div:last-child { min-width:145px; font-size:14px }
    details { margin-top:12px }
  `
})
export class SkillReport {
  @Input() words: {id:number; groupId:number; term:string; translation:string}[] = [];
  @Input() groups: {id:number; name:string}[] = [];
  names: Record<string,string> = { enUa:"EN → UA", uaEn:"UA → EN", choice:"Вибір", gap:"Пропуски", writing:"Власне речення" };
  keys = Object.keys(this.names);
  rows = signal<Profile[] | null>(null);
  failed = signal(false);
  skill = "";
  group = 0;
  query = "";
  limit = 6;
  private revision = 0;

  ngOnInit() { void this.load(); }
  async load() {
    const revision = ++this.revision;
    this.failed.set(false);
    try {
      const response = await fetch("/api/skills");
      if (!response.ok) throw Error();
      const rows = await response.json();
      if (revision === this.revision) this.rows.set(rows);
    } catch {
      if (revision === this.revision) this.failed.set(true);
    }
  }

  get filtered() {
    const words = new Map(this.words.map(w => [w.id, w]));
    const groups = new Map(this.groups.map(g => [g.id,g.name]));
    const q = this.query.trim().toLowerCase();
    return (this.rows() ?? []).flatMap(r => {
      const word = words.get(r.wordId);
      if (!word || (this.skill && r.skill !== this.skill) || (this.group && word.groupId !== this.group)
        || !(word.term + " " + word.translation).toLowerCase().includes(q)) return [];
      return [{...r, word, groupName:groups.get(word.groupId)}];
    });
  }
}
