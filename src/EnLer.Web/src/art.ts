import { Component, Input } from "@angular/core";
@Component({
  selector: "enler-icon",
  template:
    '<svg aria-hidden="true" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.8" stroke-linecap="round" stroke-linejoin="round"><path [attr.d]="paths[n]"/></svg>',
})
export class Icon {
  @Input() n = 0;
  paths = [
    "M3 3h7v7H3zM14 3h7v7h-7zM3 14h7v7H3zM14 14h7v7h-7z",
    "M12 6Q7 3 2 5v14q5-2 10 1 5-3 10-1V5q-5-2-10 1v14",
    "M2 9l10-5 10 5-10 5zM6 11v6q6 5 12 0v-6M22 9v7",
    "M5 20v-7m7 7V4m7 16V9",
    "M4 7h16q2 0 2 2v10q0 2-2 2H4q-2 0-2-2V9q0-2 2-2M8 7V4h8v3M2 12q10 4 20 0M12 13v3",
    "M2 13l8-4 5-6q5-3 4 1l-4 7 6 7-2 2-7-5-5 6-2-1 1-5z",
    "M9 18q0-3-3-6a7 7 0 1112 0q-3 3-3 6zM10 21h4",
    "M4 12h16m-6-6 6 6-6 6",
    "M9 6l6 6-6 6",
    "M12 2q2 5-2 9-2-1-2-4-10 13 4 15 13-2 5-16 0 4-2 5 1-6-3-9Z",
    "M10 3l2.5 6.5L19 12l-6.5 2.5L10 21l-2.5-6.5L1 12l6.5-2.5ZM19 2v6m-3-3h6",
  ];
}
@Component({ selector: "enler-scene", templateUrl: "./scene.html" })
export class Scene {}
