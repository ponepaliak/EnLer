import { output } from "@angular/core";
import {
  Component,
  Input,
  ChangeDetectorRef,
  inject,
  OnInit,
} from "@angular/core";
import { FormsModule } from "@angular/forms";
import { DatePipe, NgTemplateOutlet } from "@angular/common";
import { levels } from "./settings";

interface Assessment {
  grammar: boolean;
  context: boolean;
  natural: boolean;
  target: boolean;
  category: string;
  explanation: string;
  correction: string;
}

interface Item {
  assessment: Assessment | null;
  disputed: boolean;
  difficulty: string | null;
  id: number;
  wordId: number;
  level: number;
  sentence: string;
  options: string[];
  hint: boolean;
  generated: boolean;
  result: string | null;
  answer: string | null;
  answeredAt: string | null;
}
@Component({
  selector: "context-study",
  imports: [FormsModule, DatePipe, NgTemplateOutlet],
  templateUrl: "./context.html",
})
export class ContextStudy implements OnInit {
  @Input() words: {
    id: number;
    groupId: number;
    term: string;
    translation: string;
  }[] = [];
  @Input() groups: { id: number; name: string }[] = [];
  @Input() level = 2;
  private cd = inject(ChangeDetectorRef);
  rows: Item[] = [];
  selected: number[] = [];
  limit = 5;
  levels = levels;
  difficulty = "B1";
  running = false;
  prepared = 0;
  autoCheck = false;
  private timer?: ReturnType<typeof setTimeout>;
  private destroyed = false;
  categories: Record<string, string> = {
    Correct: "Правильно",
    Alternative: "Допустимий варіант",
    WrongLexeme: "Вибір слова",
    WrongForm: "Форма слова",
    CollocationError: "Сполучуваність",
    GrammarError: "Граматика",
  };
  get summary() {
    const rows = this.history.filter((x) => x.assessment && !x.disputed);
    return Object.entries(this.categories)
      .map(([key, title]) => ({
        title,
        n: rows.filter((x) => x.assessment?.category === key).length,
      }))
      .filter((x) => x.n);
  }
  evaluated = output<void>();
  adaptive = false;
  weak = false;
  aiId = 0;
  busy = false;
  message = "";
  answer = "";
  hint = false;
  feedback?: Item;
  finished = false;
  labels: Record<string, string> = {
    correct: "Правильно",
    skipped: "Пропущено",
    wrongChoice: "Хибний вибір",
    mismatch: "Не збігається зі словником",
  };
  get available() {
    return this.words.filter(
      (w) => !this.selected.length || this.selected.includes(w.groupId),
    );
  }
  get queue() {
    return this.rows
      .filter((e) => e.level === this.level && !e.result)
      .reverse();
  }
  get current(): Item | undefined {
    return this.feedback ?? this.queue[0];
  }
  get history() {
    return this.rows
      .filter((e) => e.result)
      .sort((a, b) => Date.parse(b.answeredAt!) - Date.parse(a.answeredAt!));
  }
  word(id: number) {
    return this.words.find((w) => w.id === id);
  }
  count(level: number, onlyIndependent = false) {
    return this.history.filter(
      (e) =>
        e.level === level &&
        (!onlyIndependent || (e.result === "correct" && !e.hint)),
    ).length;
  }
  toggle(id: number) {
    this.selected = this.selected.includes(id)
      ? this.selected.filter((x) => x !== id)
      : [...this.selected, id];
    this.aiId = 0;
  }
  async request(path = "", body?: unknown) {
    const response = await fetch(
      "/api/exercises" + path,
      body
        ? {
            method: "POST",
            headers: { "Content-Type": "application/json" },
            body: JSON.stringify(body),
          }
        : {},
    );
    if (!response.ok) throw Error(String(response.status));
    return response.json();
  }
  async run(action: () => Promise<void>) {
    if (this.busy) return;
    this.busy = true;
    this.message = "";
    try {
      await action();
    } catch (e) {
      this.message =
        (e as Error).message === "503"
          ? "Qwen4 недоступна або не повернула коректну оцінку. Спробу збережено."
          : "Не вдалося оновити вправи. Перевір з’єднання та онови сторінку.";
    } finally {
      this.busy = false;
      this.cd.markForCheck();
    }
  }
  ngOnInit() {
    this.run(async () => {
      if (this.level !== 0) await this.progress();
      this.rows = await this.request();
      this.hint = !!this.current?.hint;
    });
  }
  ngOnDestroy() {
    this.destroyed = true;
    clearTimeout(this.timer);
  }
  async progress() {
    const state = await this.request("/preparation/" + this.level);
    this.running = state.running;
    this.prepared = state.count;
    if (!this.running) return;
    const poll = async () => {
      if (this.destroyed) return;
      if (!this.busy) {
        try {
          const state = await this.request("/preparation/" + this.level);
          const incoming: Item[] = await this.request();
          if (!this.busy && !this.destroyed) {
            this.prepared = state.count;
            this.running = state.running;
            const ids = new Set(this.rows.map((x) => x.id));
            this.rows = [
              ...incoming.filter((x) => !ids.has(x.id)),
              ...this.rows,
            ];
            if (state.error)
              this.message =
                "Підготовка перервалася. Готові завдання збережено.";
            else if (!state.running && !state.count)
              this.message =
                "Немає доступних завдань. Спробуй інші групи або перевір підключення AI.";
            else if (state.fallback)
              this.message = "Для частини завдань використано словник.";
            this.cd.markForCheck();
          }
        } catch {
          this.running = false;
          this.message = "Онови сторінку, щоб отримати підготовлені вправи.";
          this.cd.markForCheck();
        }
      }
      if (this.running && !this.destroyed) this.timer = setTimeout(poll, 1500);
    };
    this.timer = setTimeout(poll, 1000);
  }
  stopPreparation() {
    this.run(async () => {
      const response = await fetch("/api/exercises/preparation/" + this.level, {
        method: "DELETE",
      });
      if (!response.ok) throw Error();
      this.message =
        "Підготовку зупинено. Готові завдання залишаються у черзі.";
    });
  }
  prepare() {
    this.run(async () => {
      await this.request("/prepare", {
        level: this.level,
        limit: this.limit,
        groups: this.selected,
        adaptive: this.adaptive,
        mistakes: this.weak,
        difficulty: this.difficulty,
      });
      await this.progress();
      this.rows = await this.request();
      if (!this.running && !this.queue.length)
        this.message = "Немає вправ для вибраного добору.";
    });
  }
  async evaluate(item: Item, dispute = false) {
    const updated: Item = await this.request(
      "/" + item.id + (dispute ? "/dispute" : "/assess"),
      {},
    );
    this.rows = this.rows.map((x) => (x.id === item.id ? updated : x));
    if (this.feedback?.id === item.id) this.feedback = updated;
    this.evaluated.emit();
  }
  review(item: Item, dispute = false) {
    this.run(() => this.evaluate(item, dispute));
  }
  revealHint(id: number) {
    this.run(async () => {
      await this.request("/" + id + "/hint", {});
      this.hint = true;
    });
  }
  finish() {
    if (!confirm("Завершити серію? Результати опрацьованих вправ збережуться."))
      return;
    this.run(async () => {
      const response = await fetch("/api/exercises/pending/" + this.level, {
        method: "DELETE",
      });
      if (!response.ok) throw Error();
      this.rows = await this.request();
      this.answer = "";
      this.hint = false;
    });
  }
  start(ai = false) {
    this.run(async () => {
      const result = await this.request("", {
        level: this.level,
        groups: this.selected,
        limit: ai ? 1 : this.limit,
        adaptive: this.adaptive,
        mistakes: !ai && this.weak,
        generateFor: ai ? this.aiId : null,
        difficulty: this.difficulty,
      });
      this.rows = await this.request();
      if (result.fallback)
        this.message = "Qwen4 не повернула придатного речення. ";
      if (!result.count)
        this.message +=
          this.weak && !ai
            ? "Немає доступних вправ із помилками."
            : "Потрібен приклад із точним виразом один раз. Для вибору додай щонайменше два різні вирази у словник.";
      else if (result.fallback)
        this.message += "Використано приклад зі словника.";
    });
  }
  submit(value: string) {
    const item = this.current;
    if (!item || this.feedback) return;
    this.run(async () => {
      const saved: Item = await this.request("/" + item.id, {
        answer: value,
        hint: this.hint,
      });
      this.rows = this.rows.map((r) => (r.id === saved.id ? saved : r));
      this.feedback = saved;
      if (this.autoCheck && saved.answer && saved.result !== "correct") {
        this.cd.markForCheck();
        await this.evaluate(saved);
      }
    });
  }
  next() {
    this.answer = "";
    this.hint = false;
    this.feedback = undefined;
    this.message = "";
    this.finished = !this.queue.length && !this.running;
  }
}
