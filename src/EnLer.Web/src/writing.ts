import { output } from "@angular/core";
import {
  Component,
  Input,
  OnInit,
  inject,
  ChangeDetectorRef,
} from "@angular/core";
import { FormsModule } from "@angular/forms";
import { DatePipe, NgTemplateOutlet } from "@angular/common";

interface Target {
  id: number;
  wordId: number;
  group: string;
  term: string;
  translation: string;
  example: string;
  hint: boolean;
  note: string | null;
  verdict: string | null;
  selfCheck: boolean | null;
}
interface Attempt {
  id: number;
  planned: boolean;
  situation: string | null;
  targets: Target[];
  answer: string | null;
  submitted: string | null;
  feedback: string | null;
  correction: string | null;
  grammar: boolean | null;
  natural: boolean | null;
  context: boolean | null;
  disputed: boolean;
}
@Component({
  selector: "writing-study",
  imports: [FormsModule, DatePipe, NgTemplateOutlet],
  templateUrl: "./writing.html",
})
export class WritingStudy implements OnInit {
  evaluated = output<void>();
  adaptive = false;
  @Input() analytics = false;
  @Input() groups: { id: number; name: string }[] = [];
  @Input() words: { id: number; term: string; groupId: number }[] = [];
  private cd = inject(ChangeDetectorRef);
  rows: Attempt[] = [];
  current?: Attempt;
  selected: number[] = [];
  hints: number[] = [];
  size = 2;
  text = "";
  busy = "";
  error = "";
  message = "";
  ready = false;
  labels: Record<string, string> = {
    Correct: "Правильно",
    Missing: "Не використано",
    WrongForm: "Форма слова",
    WrongLexeme: "Інший вираз",
    CollocationError: "Сполучуваність",
    GrammarError: "Граматика",
  };
  get pool() {
    return this.words.filter(
      (w) => !this.selected.length || this.selected.includes(w.groupId),
    );
  }
  get enough() {
    return (
      new Set(this.pool.map((w) => w.groupId)).size >= 2 &&
      new Set(this.pool.map((w) => w.term.trim().toLowerCase())).size >=
        this.size
    );
  }
  get history() {
    return this.rows.filter((r) => r.answer);
  }
  get stats() {
    const map = new Map<
      number,
      {
        term: string;
        total: number;
        correct: number;
        help: number;
        self: number;
      }
    >();
    for (const row of this.history) {
      for (const t of row.targets) {
        const s = map.get(t.wordId) ?? {
          term: t.term,
          total: 0,
          correct: 0,
          help: 0,
          self: 0,
        };
        if (!row.disputed && t.verdict) {
          s.total++;
          if (t.verdict === "Correct" && !t.hint) s.correct++;
        }
        if (t.hint) s.help++;
        if (t.selfCheck !== null) s.self++;
        map.set(t.wordId, s);
      }
    }
    return Array.from(map.values());
  }
  async api<T>(
    path = "",
    body?: unknown,
    method = body ? "POST" : "GET",
  ): Promise<T> {
    const response = await fetch("/api/writing" + path, {
      method,
      headers: { "Content-Type": "application/json" },
      body: JSON.stringify(body),
    });
    if (!response.ok)
      throw new Error(
        response.status === 503
          ? "Qwen4 не надала оцінку. Відповідь збережено. Скористайся самоперевіркою або повтори запит."
          : response.status === 409
            ? "Завдання вже змінено. Онови сторінку."
            : response.status === 400
              ? "Перевір кількість виразів, групи й текст відповіді."
              : "Помилка сервера. Спробуй ще раз.",
      );
    return response.status === 204 ? (undefined as T) : response.json();
  }
  async run(status: string, fn: () => Promise<void>) {
    if (this.busy) return;
    this.busy = status;
    this.error = "";
    this.message = "";
    try {
      await fn();
    } catch (e) {
      this.error =
        e instanceof TypeError
          ? "Немає зв’язку із сервером."
          : (e as Error).message;
    } finally {
      this.busy = "";
      this.cd.markForCheck();
    }
  }
  ngOnInit() {
    this.run("Завантаження…", async () => {
      this.rows = await this.api<Attempt[]>();
      this.ready = true;
      if (this.analytics) return;
      this.current = this.rows.find((r) => !r.answer);
      if (this.current) {
        try {
          const saved = JSON.parse(
            localStorage.getItem("enler.writing") || "null",
          );
          if (saved?.id === this.current.id) {
            this.text = saved.text;
            this.hints = saved.hints;
          }
        } catch {
          this.message = "Чернетка недоступна.";
        }
      }
    });
  }
  update(row: Attempt) {
    const exists = this.rows.some((x) => x.id === row.id);
    this.rows = exists
      ? this.rows.map((x) => (x.id === row.id ? row : x))
      : [row, ...this.rows];
    if (!this.analytics) this.current = row;
    else this.evaluated.emit();
  }
  saveDraft() {
    try {
      localStorage.setItem(
        "enler.writing",
        JSON.stringify({
          id: this.current?.id,
          text: this.text,
          hints: this.hints,
        }),
      );
    } catch {
      this.message = "Браузер не дозволив зберегти чернетку.";
    }
  }
  clearDraft() {
    this.text = "";
    this.hints = [];
    try {
      localStorage.removeItem("enler.writing");
    } catch {}
  }
  reveal(id: number) {
    this.hints.push(id);
    this.saveDraft();
  }
  toggle(id: number) {
    this.selected = this.selected.includes(id)
      ? this.selected.filter((g) => g !== id)
      : [...this.selected, id];
  }
  begin(ai = false, retry?: number) {
    this.run(ai ? "Qwen4 добирає ситуацію…" : "Добираємо вирази…", async () => {
      const row = await this.api<Attempt>("", {
        count: this.size,
        groups: this.selected,
        adaptive: this.adaptive,
        ai,
        retry,
      });
      this.clearDraft();
      this.update(row);
      if (ai && !row.planned)
        this.message =
          "Ситуацію від Qwen4 не отримано. Доступний локальний добір.";
    });
  }
  discard(row: Attempt) {
    if (
      this.busy ||
      !confirm("Відкласти цей набір? Незбережену чернетку буде видалено.")
    )
      return;
    this.run("Оновлення…", async () => {
      await this.api("/" + row.id, undefined, "DELETE");
      this.rows = this.rows.filter((r) => r.id !== row.id);
      this.current = undefined;
      this.clearDraft();
    });
  }
  submit(row: Attempt, ai: boolean) {
    if (!this.text.trim()) return;
    this.run(ai ? "Qwen4 перевіряє речення…" : "Збереження…", async () => {
      this.update(
        await this.api<Attempt>("/" + row.id + "/submit", {
          text: this.text,
          hints: this.hints,
        }),
      );
      this.clearDraft();
      this.cd.markForCheck();
      if (ai)
        this.update(await this.api<Attempt>("/" + row.id + "/assess", {}));
    });
  }
  action(row: Attempt, op: string, data = {}) {
    this.run(
      op === "assess" ? "Qwen4 перевіряє речення…" : "Збереження…",
      async () =>
        this.update(await this.api<Attempt>("/" + row.id + "/" + op, data)),
    );
  }
  reset() {
    this.current = undefined;
    this.error = "";
    this.message = "";
  }
}
