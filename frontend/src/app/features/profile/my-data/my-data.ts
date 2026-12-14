import { DOCUMENT } from '@angular/common';
import { Component, inject, signal } from '@angular/core';
import { finalize } from 'rxjs';
import { ApiError } from '../../../core/models/api-error.model';
import { NotificationService } from '../../../core/services/notification.service';
import { PersonalDataService } from '../../../core/services/personal-data.service';
import { toDateParam } from '../../../shared/utils/date-time';
import { saveFile } from '../../../shared/utils/save-file';

/**
 * "Your data" on the profile (ADR-0073): everything SmartDesk keeps about the user, saved as one
 * file at a press - KVKK's right of access without asking anyone.
 */
@Component({
  selector: 'app-my-data',
  styleUrl: './my-data.scss',
  templateUrl: './my-data.html',
})
export class MyData {
  private readonly personalData = inject(PersonalDataService);
  private readonly notifications = inject(NotificationService);
  private readonly document = inject(DOCUMENT);

  protected readonly busy = signal(false);
  protected readonly error = signal<string | null>(null);

  protected download(): void {
    this.busy.set(true);
    this.error.set(null);
    this.personalData
      .download()
      .pipe(finalize(() => this.busy.set(false)))
      .subscribe({
        next: (file) => {
          const name = `smartdesk-my-data-${toDateParam(new Date())}.json`;
          saveFile(file, name, this.document);
          this.notifications.success(
            $localize`:@@myData.downloaded:Your data was downloaded as ${name}:file:.`,
          );
        },
        // An unreachable or failing server is said for every screen; the limit is said here, as a
        // file's error comes without the API's words.
        error: (error: unknown) => {
          if (error instanceof ApiError && error.status === 429) {
            this.error.set(
              $localize`:@@myData.tooMany:You've downloaded your data several times this minute. Try again in a minute.`,
            );
          }
        },
      });
  }
}
