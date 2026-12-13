import { phone, connect, MobilePanel, InstallPhone } from "./mobile";
import { BackupPanel } from "./backups";
import { SkillReport } from "./skills";
import { WritingStudy } from "./writing";
import { ContextStudy } from "./context";
import { TutorSettings, emptyNotes, Notes, tutor, levels } from "./settings";
import { bootstrapApplication } from "@angular/platform-browser";
import {
  ChangeDetectorRef,
  Component,
  ElementRef,
  inject,
  ViewChild,
} from "@angular/core";
import { CommonModule } from "@angular/common";
import { FormsModule } from "@angular/forms";
import { Icon, Scene } from "./art";

interface Group {
  id: number;
  name: string;
}
interface Word {
  notes?: Notes | null;
  id: number;
  groupId: number;
  term: string;
  translation: string;
  alternatives: string;
  example: string;
  dueAt: string;
  intervalDays: number;
  reverseDueAt: string;
  reverseIntervalDays: number;
}
interface Session {
  token: string;
  practice: boolean;
  reverse: boolean;
  remaining: number[];
  completed: number;
}
interface Review {
  practice: boolean;
  reverse: boolean | null;
  wordId: number;
  rating: number;
  reviewedAt: string;
}

async function api<T>(
  path: string,
  method = "GET",
  data?: unknown,
): Promise<T> {
  const res = await fetch("/api/" + path, {
    method,
    headers: data ? { "Content-Type": "application/json" } : {},
    body: JSON.stringify(data),
  });
  if (!res.ok) {
    if (path.startsWith("session") || path === "reviews")
      throw new Error(
        "Черга змінилася або недоступна. Онови дані перед продовженням.",
      );
    if (res.status === 409)
      throw new Error(
        "Конфлікт даних. Перевір назву, дублікати й наявність слів у групі.",
      );
    if (res.status === 400)
      throw new Error("Перевір заповнення полів та довжину тексту.");
    throw new Error("Запит не виконано. Код " + res.status);
  }
  if (method === "GET") return res.json();
  return undefined as T;
}

@Component({
  selector: "enler-app",
  imports: [
    MobilePanel, InstallPhone,
    BackupPanel,
    SkillReport,
    WritingStudy,
    TutorSettings,
    ContextStudy,
    CommonModule,
    FormsModule,
    Icon,
    Scene,
  ],
  templateUrl: "./app.html",
})
class App {
  @ViewChild("editor") editor!: ElementRef<HTMLDialogElement>;
  private cd = inject(ChangeDetectorRef);
  phone = phone;
  pages = ["Огляд", "Словник", "Навчання", "Аналітика", ...(phone ? [] : ["AI"])];
  levels = levels;
  suggested = false;
  ratings = ["Знову", "Важко", "Добре", "Легко"];
  level = 1;
  page = 0;
  busy = false;
  error = "";
  loaded = false;
  groups: Group[] = [];
  words: Word[] = [];
  reviews: Review[] = [];
  query = "";
  filter = 0;
  draft = {
    notes: emptyNotes(),
    alternatives: "",
    groupId: 0,
    term: "",
    translation: "",
    example: "",
  };
  groupName = "";
  mode: "group" | "word" | "import" = "group";
  pasted = "";
  editingId = 0;
  deleting = false;
  session: Session | null = null;
  selected: number[] = [];
  adaptive = false;
  practice = false;
  limit = 10;
  get eligible() {
    return this.words.filter(
      (w) =>
        (!this.selected.length || this.selected.includes(w.groupId)) &&
        (this.practice ||
          Date.parse(this.reverse ? w.reverseDueAt : w.dueAt) <= this.now),
    );
  }
  toggleGroup(id: number) {
    this.selected = this.selected.includes(id)
      ? this.selected.filter((x) => x !== id)
      : [...this.selected, id];
  }
  get stats() {
    const w = this.words.find((x) => x.id === this.editingId);
    if (!w) return [];
    return [false, true].map((reverse) => {
      const rows = this.reviews.filter(
        (r) => r.wordId === w.id && r.reverse === reverse,
      );
      return {
        label: reverse ? "UA → EN" : "EN → UA",
        count: rows.length,
        correct: rows.filter((r) => r.rating >= 3).length,
        last: rows[0],
        ready: Date.parse(reverse ? w.reverseDueAt : w.dueAt) <= this.now,
        due: reverse ? w.reverseDueAt : w.dueAt,
      };
    });
  }
  step = 0;
  reverse = false;
  shown = false;
  active = false;
  now = Date.now();
  get current() {
    return this.words.find((w) => w.id === this.session?.remaining[0]);
  }
  get due() {
    return this.words.filter((w) => Date.parse(w.dueAt) <= this.now);
  }
  get visible() {
    const q = this.query.trim().toLowerCase();
    return this.words.filter(
      (w) =>
        (!this.filter || w.groupId === this.filter) &&
        [w.term, w.translation, w.example].join(" ").toLowerCase().includes(q),
    );
  }
  get breakdown() {
    return this.groups.map((g) => {
      const words = this.words.filter((w) => w.groupId === g.id);
      const count = words.length;
      const ready = words.filter((w) => Date.parse(w.dueAt) <= this.now).length;
      return {
        ...g,
        count,
        ready,
        progress: count ? Math.round((100 * (count - ready)) / count) : 0,
      };
    });
  }
  get hard() {
    return this.words
      .map((w) => ({
        ...w,
        misses: this.reviews.filter((r) => r.wordId === w.id && r.rating <= 2)
          .length,
      }))
      .filter((w) => w.misses)
      .sort((a, b) => b.misses - a.misses)
      .slice(0, 4);
  }
  get week() {
    const days = Array.from({ length: 7 }, (_, i) => {
      const day = new Date(this.now);
      day.setDate(day.getDate() - 6 + i);
      const count = this.reviews.filter(
        (r) => new Date(r.reviewedAt).toDateString() === day.toDateString(),
      ).length;
      return {
        label: ["Нд", "Пн", "Вт", "Ср", "Чт", "Пт", "Сб"][day.getDay()],
        count,
      };
    });
    return {
      days,
      total: days.reduce((s, d) => s + d.count, 0),
      max: Math.max(1, ...days.map((d) => d.count)),
    };
  }
  groupLabel(id: number) {
    return this.groups.find((g) => g.id === id)?.name;
  }
  term(id: number) {
    return this.words.find((w) => w.id === id)?.term || "Видалене слово";
  }
  frequency(rating: number) {
    return this.reviews.filter((r) => r.rating === rating).length;
  }
  ngOnInit() {
    this.retry();
    setInterval(() => {
      this.now = Date.now();
      this.cd.markForCheck();
    }, 30000);
  }
  async run(action: () => Promise<void>) {
    if (this.busy) return;
    this.busy = true;
    this.error = "";
    try {
      await action();
    } catch (e) {
      this.error =
        e instanceof TypeError
          ? "Не вдалося з’єднатися із сервером."
          : String((e as Error).message);
    } finally {
      this.busy = false;
      this.cd.markForCheck();
    }
  }
  async reload() {
    const [groups, words, reviews, state] = await Promise.all([
      api<Group[]>("groups"),
      api<Word[]>("words"),
      api<Review[]>("reviews"),
      api<{ session: Session | null }>("session"),
    ]);
    this.session = state.session;
    this.selected = this.selected.filter((id) =>
      groups.some((g) => g.id === id),
    );
    if (this.session) {
      this.step = this.session.completed;
      this.reverse = this.session.reverse;
      this.practice = this.session.practice;
    }
    this.groups = groups;
    this.words = words;
    this.reviews = reviews.sort(
      (a, b) => Date.parse(b.reviewedAt) - Date.parse(a.reviewedAt),
    );
    this.now = Date.now();
    this.loaded = true;
    if (!this.groupLabel(this.filter)) this.filter = 0;
  }
  retry() {
    this.run(() => this.reload());
  }
  go(page: number, filter = 0) {
    if (this.busy) return;
    this.page = page;
    this.filter = filter;
    this.query = "";
    this.active = false;
    this.now = Date.now();
    window.scrollTo(0, 0);
  }
  editGroup(id = 0) {
    this.mode = "group";
    this.editingId = id;
    this.groupName = this.groupLabel(id) || "";
    this.open();
  }
  editWord(w?: Word) {
    this.suggested = false;
    this.mode = "word";
    this.editingId = w?.id || 0;
    this.draft = {
      notes: { ...(w?.notes ?? emptyNotes()) },
      groupId: w?.groupId || this.filter || this.groups[0].id,
      term: w?.term || "",
      translation: w?.translation || "",
      alternatives: w?.alternatives || "",
      example: w?.example || "",
    };
    this.open();
  }
  fillWord() {
    const term = this.draft.term.trim();
    if (!term) return;
    if (
      (this.draft.translation ||
        this.draft.example ||
        Object.values(this.draft.notes).some(Boolean)) &&
      !confirm(
        "Замінити переклад, приклади й нотатки у формі пропозицією Qwen4? Дані у словнику зміняться лише після збереження.",
      )
    )
      return;
    this.run(async () => {
      const { translation, examples, ...rest } = await tutor<
        Omit<Notes, "examples"> & { translation: string; examples: string[] }
      >("lookup", "POST", { term });
      this.draft.translation = translation;
      this.draft.example = examples[0];
      this.draft.notes = { ...rest, examples: examples.slice(1).join("\n") };
      this.suggested = true;
    });
  }
  open() {
    this.deleting = false;
    this.error = "";
    this.editor.nativeElement.showModal();
  }
  importWords() {
    this.mode = "import";
    this.editingId = 0;
    this.pasted = "";
    this.draft.groupId = this.filter || this.groups[0].id;
    this.open();
  }
  async submitImport() {
    const lines = this.pasted.split(/\r?\n/).filter((s) => s.trim());
    if (!lines.length || lines.length > 200)
      throw new Error("Встав від 1 до 200 рядків.");
    const items = lines.map((line, i) => {
      const fields = line
        .split(line.includes("\t") ? "\t" : /\s+[—–-]\s+/)
        .map((s) => s.trim());
      const [term, translation, example = ""] = fields;
      if (!term || !translation || fields.length > 3)
        throw new Error("Перевір формат рядка №" + (i + 1) + ".");
      return { term, translation, example };
    });
    const groupId = this.draft.groupId;
    await api("import", "POST", { groupId, items });
    this.close();
    this.query = "";
    this.filter = groupId;
    await this.reload();
  }
  close() {
    this.error = "";
    this.editor.nativeElement.close();
  }
  save() {
    if (this.mode === "import") {
      this.run(() => this.submitImport());
      return;
    }
    const group = this.mode === "group";
    const path =
      (group ? "groups" : "words") +
      (this.editingId ? "/" + this.editingId : "");
    const data = group
      ? { name: this.groupName.trim() }
      : {
          ...this.draft,
          term: this.draft.term.trim(),
          translation: this.draft.translation.trim(),
          example: this.draft.example.trim(),
        };
    this.run(async () => {
      await api(
        path,
        this.deleting ? "DELETE" : this.editingId ? "PUT" : "POST",
        this.deleting ? undefined : data,
      );
      this.close();
      this.query = "";
      if (!group && !this.deleting && this.filter)
        this.filter = this.draft.groupId;
      await this.reload();
    });
  }
  begin(quick = false) {
    if (this.busy) return;
    this.level = 1;
    this.go(2);
    this.shown = false;
    if (this.session) {
      this.active = true;
      return;
    }
    this.run(async () => {
      await api(
        "session",
        "POST",
        quick
          ? { groups: [], limit: 500, reverse: false, practice: false }
          : {
              groups: this.selected,
              limit: this.limit,
              reverse: this.reverse,
              practice: this.practice,
              adaptive: this.adaptive,
            },
      );
      await this.reload();
      this.active = !!this.session;
    });
  }
  discard() {
    if (
      !this.session ||
      !confirm("Завершити сесію достроково? Усі оцінки збережуться.")
    )
      return;
    const token = this.session.token;
    this.run(async () => {
      await api("session/" + token, "DELETE");
      this.active = false;
      await this.reload();
    });
  }
  rate(rating: number) {
    this.run(async () => {
      if (!this.current || !this.session) return;
      await api("reviews", "POST", {
        wordId: this.current.id,
        rating,
        token: this.session.token,
      });
      this.step++;
      this.shown = false;
      await this.reload();
    });
  }
}
connect().then(ok => { if (ok) void bootstrapApplication(App); });
