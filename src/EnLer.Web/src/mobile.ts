import { Component, signal } from "@angular/core";
import { FormsModule } from "@angular/forms";
import { DatePipe } from "@angular/common";

interface MobileState {
  addresses: string[];
  url: string | null;
  link: string | null;
  qr: string | null;
  expires: string;
  paired: boolean;
}

@Component({
  selector: "mobile-panel",
  imports: [FormsModule, DatePipe],
  template: `
    <article>
      <details (toggle)="open($event)">
        <summary>Мобільні пристрої</summary>
        <p>Підключи один телефон через домашній Wi-Fi. Залиш EnLer відкритим на ПК під час навчання.</p>
        @if (state(); as s) {
          @if (!s.url) {
            @if (s.addresses.length) {
              <label>Адреса ПК у домашній мережі
                <select [(ngModel)]="address">
                  @for (ip of s.addresses; track ip) { <option [value]="ip">{{ ip === '127.0.0.1' ? 'USB · 127.0.0.1' : ip }}</option> }
                </select>
              </label>
              @if (address === '127.0.0.1') {
                <p>Підключи Android через USB і виконай на ПК <code>adb reverse tcp:5191 tcp:5191</code>. Потрібні Android Platform Tools і дозвіл налагодження USB.</p>
              } @else {
                <p>HTTP без шифрування. Використовуй тільки довірену домашню мережу. Через Wi-Fi Chrome може дозволити лише ярлик.</p>
              }
              <button class="space" [disabled]="busy()" (click)="run('start')">Увімкнути доступ</button>
            } @else {
              <p>Не знайдено приватної IPv4-адреси. Перевір Wi-Fi або Ethernet.</p>
            }
          } @else {
            <p><b>{{ s.url }}</b> · {{ s.paired ? 'Телефон прив’язано' : 'Очікуємо підключення' }}</p>
            <p>Відкрий запрошення в Chrome. Хто скористається ним першим, отримає доступ до словника, його редагування та вправ. Сеанс діє до 12 годин. Після вимкнення доступу потрібне нове запрошення.</p>
            @if (s.qr) {
              <img [src]="'data:image/png;base64,' + s.qr" width="224" alt="Одноразовий QR-код EnLer" />
              <p>Запрошення дійсне до {{ s.expires | date:'HH:mm:ss' }}. Не передавай його іншим.</p>
              <input aria-label="Посилання для телефона" readonly [value]="s.link" (click)="$any($event.target).select()" />
            }
            <div class="row wrap space">
              <button [disabled]="busy()" (click)="run('invite')">Створити QR-код</button>
              <button class="soft" [disabled]="busy()" (click)="run('stop')">Вимкнути доступ</button>
              <button class="soft" [disabled]="busy()" (click)="run('')">Оновити стан</button>
            </div>
          }
          @if (s.paired || s.link) {
            <button class="link space" [disabled]="busy()" (click)="run('revoke')">Скасувати запрошення й від’єднати телефон</button>
          }
        }
        <p role="status">{{ busy() ? 'Зачекай…' : message() }}</p>
      </details>
    </article>
  `,
  styles: `
    :host {display:block; margin-top:18px}
    summary {cursor:pointer; font-weight:700; font-size:18px}
    code {overflow-wrap:anywhere}
    img {max-width:100%}
    select {max-width:320px}
  `
})
export class MobilePanel {
  state = signal<MobileState | null>(null);
  busy = signal(false);
  message = signal("");
  address = "";
  open(e: Event) {
    if ((e.target as HTMLDetailsElement).open) void this.run("");
  }
  async run(action: string) {
    if (this.busy()) return;
    this.busy.set(true);
    this.message.set("");
    try {
      const suffix = action === "start" ? "?address=" + encodeURIComponent(this.address) : "";
      const res = await fetch("/api/mobile" + (action ? "/" + action : "") + suffix, {
        method: action ? "POST" : "GET", headers: {"X-Enler":"mobile"}
      });
      if (!res.ok) throw Error();
      const state: MobileState = await res.json();
      this.state.set(state);
      if (!state.addresses.includes(this.address)) this.address = state.addresses[0] || "";
    } catch {
      this.message.set("Не вдалося змінити стан доступу. Перевір адресу ПК і доступність порту 5191.");
    } finally { this.busy.set(false); }
  }
}

interface InstallEvent extends Event {
  prompt(): Promise<unknown>;
  userChoice: Promise<{outcome:string}>;
}
declare global {
  interface Window { enlerPhone?: boolean; installRequest?: InstallEvent; }
}

export const phone = !!window.enlerPhone;

export async function connect() {
  if (!phone) return true;
  const invite = location.hash.match(/^#join=([A-F0-9]{64})$/)?.[1];
  if (location.hash) history.replaceState(null,"","/");
  try {
    const response = invite
      ? await fetch("/pair",{method:"POST",headers:{"X-Invite":invite}})
      : await fetch("/api/connected");
    if (response.ok) return true;
  } catch {}
  document.querySelector("enler-app")!.innerHTML =
    '<main><article><h1>Підключи EnLer</h1><p>На ПК відкрий «Огляд» → «Мобільні пристрої». Увімкни доступ і відскануй новий QR-код.</p><button>Спробувати ще</button></article></main>';
  document.querySelector("button")!.onclick = () => location.reload();
  return false;
}

@Component({
  selector:"install-phone",
  template:`
    @if (visible()) {
      <dialog #box aria-label="Установити EnLer" (close)="dismiss()">
        <img src="/icon-192.png" alt="" width="72" />
        <h2>{{ secure ? 'Установити EnLer на телефон?' : 'Додати EnLer на головний екран?' }}</h2>
        <p>Запускай навчання з головного екрана. Для роботи потрібен зв’язок із ПК.</p>
        @if (ready()) {
          <button (click)="install()">Установити</button>
        } @else {
          @if (!secure) {
            <p>Через HTTP у Wi-Fi скористайся меню Chrome ⋮ → «Додати на головний екран» → «Створити ярлик».</p>
          } @else {
          <p>Якщо кнопка ще недоступна, відкрий меню Chrome ⋮ → «Додати на головний екран» → «Установити».</p>
          }
        }
        <button class="link space" (click)="box.close()">Не зараз</button>
      </dialog>
      <button class="soft space" (click)="box.showModal()">{{ secure ? 'Установити EnLer' : 'Як додати ярлик' }}</button>
    }
  `,
  styles: 'dialog{width:min(390px,90vw);padding:24px;border-radius:22px}dialog::backdrop{background:#19153366}'
})
export class InstallPhone {
  secure = window.isSecureContext;
  visible = signal(!matchMedia("(display-mode: standalone)").matches && !localStorage.getItem("enler.installed"));
  ready = signal(!!window.installRequest);
  ngAfterViewInit() {
    const dialog = document.querySelector<HTMLDialogElement>("install-phone dialog");
    if (dialog && !sessionStorage.getItem("enler.dismissed")) dialog.showModal();
    window.addEventListener("beforeinstallprompt", () => this.ready.set(true));
    window.addEventListener("appinstalled", () => {
      localStorage.setItem("enler.installed","1");
      this.visible.set(false);
    });
  }
  dismiss() { sessionStorage.setItem("enler.dismissed","1"); }
  async install() {
    const event = window.installRequest;
    if (!event) return;
    window.installRequest = undefined;
    this.ready.set(false);
    try {
      await event.prompt();
      if ((await event.userChoice).outcome === "accepted") this.visible.set(false);
    } catch { this.ready.set(false); }
  }
}
