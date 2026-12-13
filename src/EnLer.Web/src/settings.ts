import { Component, inject, ChangeDetectorRef, OnInit } from "@angular/core";
import { FormsModule } from "@angular/forms";

export const emptyNotes = () => ({
  ipa: "",
  cefr: "",
  kind: "",
  explanation: "",
  synonyms: "",
  mistakes: "",
  examples: "",
});
export type Notes = ReturnType<typeof emptyNotes>;
export const levels = ["A1", "A2", "B1", "B2", "C1", "C2"];
interface Preferences {
  enabled: boolean;
  temperature: number;
  timeout: number;
}
interface Status {
  settings: Preferences;
  allowed: boolean;
  online: boolean;
  listed: boolean;
  model: string;
  cache: number;
  pending: number;
}
export async function tutor<T>(
  route: string,
  method = "GET",
  data?: unknown,
): Promise<T> {
  const response = await fetch("/api/ai/" + route, {
    method,
    headers: { "Content-Type": "application/json" },
    body: JSON.stringify(data),
  });
  if (!response.ok)
    throw Error(
      response.status === 503
        ? "Qwen4 не відповіла або повернула непридатні дані. Перевір налаштування AI."
        : "Не вдалося виконати запит. Перевір параметри й підключення.",
    );
  return response.json();
}

@Component({
  selector: "tutor-settings",
  imports: [FormsModule],
  templateUrl: "./settings.html",
})
export class TutorSettings implements OnInit {
  state?: Status;
  busy = false;
  notice = "";
  private cd = inject(ChangeDetectorRef);
  ngOnInit() {
    this.refresh();
  }
  async refresh(action = "read") {
    if (this.busy) return;
    this.busy = true;
    this.notice = "";
    try {
      if (action === "test") {
        const reply = await tutor<{ translation: string; ms: number }>(
          "test",
          "POST",
          {},
        );
        this.notice =
          "learn a language → " +
          reply.translation +
          " · " +
          (reply.ms / 1000).toFixed(1) +
          " с";
      } else {
        if (action === "save") {
          await tutor("settings", "PUT", this.state!.settings);
          this.notice = "Налаштування збережено.";
        }
        this.state = await tutor<Status>("settings");
      }
    } catch (e) {
      this.notice = (e as Error).message;
    } finally {
      this.busy = false;
      this.cd.markForCheck();
    }
  }
}
