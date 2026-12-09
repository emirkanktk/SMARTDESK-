import { Component, input } from '@angular/core';
import { LobbyWelcome as Welcome } from '../../core/models/lobby.model';
import { Icon } from '../../shared/components/icon/icon';

/**
 * The visitors who've just arrived (ADR-0069), greeted on a lobby screen by their first name, with
 * their host's, when their host asked for it: big enough to read on the way in, for the ten
 * minutes after they've said they're here.
 */
@Component({
  imports: [Icon],
  selector: 'app-lobby-welcome',
  host: { role: 'status' },
  template: `
    @for (welcome of welcomes(); track welcome.id) {
      <div class="welcome">
        <span class="welcome-icon"><app-icon name="badge" /></span>
        <p class="welcome-text">
          <span class="welcome-hello" i18n="@@lobby.welcome"
            >Welcome, {{ welcome.visitorName }}!</span
          >
          @if (welcome.hostName) {
            <span class="welcome-host" i18n="@@lobby.welcomeHost"
              >{{ welcome.hostName }} will be right with you.</span
            >
          }
        </p>
      </div>
    }
  `,
  styles: `
    :host {
      display: grid;
      gap: clamp(0.5rem, 1vw, 1rem);
    }
    .welcome {
      display: flex;
      align-items: center;
      gap: clamp(0.75rem, 1.5vw, 1.5rem);
      padding: clamp(0.875rem, 1.6vw, 1.75rem) clamp(1rem, 2vw, 2rem);
      border-left: 0.5rem solid var(--color-success);
      border-radius: var(--radius-lg);
      background: linear-gradient(100deg, var(--color-success-soft), var(--color-surface) 80%);
      box-shadow: var(--shadow-xs);
      animation: welcome-in 0.6s var(--ease-out) both;
    }
    @keyframes welcome-in {
      from {
        opacity: 0;
        transform: translateY(0.5rem);
      }
    }
    @media (prefers-reduced-motion: reduce) {
      .welcome {
        animation: none;
      }
    }
    .welcome-icon {
      display: inline-flex;
      color: var(--color-success);
      font-size: clamp(2rem, 3.5vw, 3.5rem);
    }
    .welcome-text {
      display: grid;
      margin: 0;
      min-width: 0;
    }
    .welcome-hello {
      font-size: clamp(1.5rem, 3vw, 3rem);
      font-weight: 800;
      line-height: 1.15;
      overflow-wrap: anywhere;
    }
    .welcome-host {
      color: var(--color-text-muted);
      font-size: clamp(1rem, 1.8vw, 1.75rem);
    }
  `,
})
export class LobbyWelcome {
  readonly welcomes = input.required<Welcome[]>();
}
