import { Component, signal } from "@angular/core";
import { DatePipe } from "@angular/common";

interface Backup { name: string; length: number; created: string }

@Component({
  selector: "backup-panel",
  imports: [DatePipe],
  template: `
    <article>
      <details (toggle)="opened($event)">
        <summary>Резервні копії</summary>
        <p>EnLer зберігає 14 останніх щоденних копій на цьому комп’ютері. Завантаж копію на інший диск, щоб захистити словник і прогрес.</p>
        <div class="row wrap">
          <button [disabled]="busy()" (click)="run('create')">Створити копію</button>
          <button class="soft" [disabled]="busy()" (click)="picker.click()">Відновити з файлу</button>
          <input hidden #picker type="file" accept=".db" (change)="pick(picker)" />
        </div>
        <p role="status">{{ busy() ? 'Зачекай…' : message() }}</p>
        <div class="copies">
          @for (item of items(); track item.name) {
            <div class="row wrap between copy">
              <div><b>{{ label(item.name) }}</b>
                <small>{{ item.created | date:'dd.MM.yyyy HH:mm:ss' }} · {{ size(item.length) }} КБ</small>
              </div>
              <div class="row wrap">
                <a [href]="'/api/backups/' + item.name" [download]="item.name">Завантажити</a>
                <button class="soft" [disabled]="busy()" (click)="restore(item)">Відновити</button>
              </div>
            </div>
          }
        </div>
        <p>Копія містить усю базу, включно з історією, налаштуваннями та кешем AI. Чернетки браузера зберігаються окремо. Використовуй лише власні файли EnLer.</p>
      </details>
    </article>
  `,
  styles: `
    :host {display:block; margin-top:18px}
    summary {cursor:pointer; font-weight:700; font-size:18px}
    .copies {max-height:360px; overflow:auto}
    .copy {padding:12px 0; border-top:1px solid #ddd}
    small {display:block}
    a {color:#5339bf}
    input[hidden] {display:none}
  `
})
export class BackupPanel {
  items = signal<Backup[]>([]);
  busy = signal(false);
  message = signal("");
  size(bytes: number) { return Math.ceil(bytes / 1024); }
  label(name: string) {
    if (name.startsWith("daily-")) return "Щоденна";
    if (name.startsWith("before-restore-")) return "Перед відновленням";
    if (name.startsWith("before-migration-")) return "Перед оновленням";
    return "Ручна";
  }
  opened(event: Event) {
    if ((event.target as HTMLDetailsElement).open) void this.run("list");
  }
  pick(input: HTMLInputElement) {
    const file = input.files?.[0];
    input.value = "";
    if (file) this.restore(file);
  }
  restore(item: Backup | File) {
    const title = item instanceof File ? item.name : new Date(item.created).toLocaleString("uk-UA");
    if (confirm("Відновити копію «" + title + "»? Поточний словник, прогрес і налаштування буде замінено. Перед цим EnLer збереже окрему копію. Чернетку речення в цьому вікні буде видалено. Закрий інші вікна EnLer.")) {
      void this.run("restore", item);
    }
  }
  async run(action: "list" | "create" | "restore", item?: Backup | File) {
    if (this.busy()) return;
    this.busy.set(true);
    this.message.set("");
    const url = "/api/backups";
    try {
      if (action !== "list") {
        const file = item instanceof File ? item : undefined;
        const query = item && !file ? "?name=" + encodeURIComponent(item.name) : "";
        const result = await fetch(url + (item ? "/restore" + query : ""), {
          method: "POST", body: file, headers: {"X-Enler": item ? "restore" : "backup"}
        });
        if (result.status === 409) {
          this.message.set("База зайнята. Закрий інший сервер EnLer та дочекайся завершення вправ і запитів AI.");
          return;
        }
        if (result.status === 413) {
          this.message.set("Файл перевищує ліміт 256 МБ.");
          return;
        }
        if (!result.ok) {
          this.message.set(item ? "Не вдалося відновити копію. Перевір файл і сумісність версії." : "Не вдалося створити копію.");
          return;
        }
        if (item) {
          try { localStorage.removeItem("enler.writing"); } catch {}
          location.reload();
          return;
        }
        this.message.set("Копію створено.");
      }
      const response = await fetch(url);
      if (!response.ok) throw Error();
      this.items.set(await response.json());
    } catch {
      this.message.set("Не вдалося отримати дані. Перевір роботу сервера.");
    } finally {
      this.busy.set(false);
    }
  }
}
