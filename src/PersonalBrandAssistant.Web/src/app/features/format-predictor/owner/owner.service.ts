import { Injectable, inject } from '@angular/core';
import { HttpClient } from '@angular/common/http';
import { Observable } from 'rxjs';
import { OwnerChannel, OwnerChannels, OwnerNote, OwnerRegistration, ShortGuessCheck } from './owner.model';

/** The owner's own channels (slice 8). Registration locks the predictions; a note is the only thing added later. */
@Injectable({ providedIn: 'root' })
export class OwnerChannelsService {
  private readonly http = inject(HttpClient);
  private readonly baseUrl = '/api/format-predictor/owner-channels';

  get(): Observable<OwnerChannels> {
    return this.http.get<OwnerChannels>(this.baseUrl);
  }

  register(registration: OwnerRegistration): Observable<OwnerChannel> {
    return this.http.post<OwnerChannel>(this.baseUrl, registration);
  }

  addNote(channelRowId: string, text: string): Observable<OwnerNote> {
    return this.http.post<OwnerNote>(`${this.baseUrl}/${channelRowId}/notes`, { text });
  }

  /** Live calls on the owner's analytics connection; the server keeps a good answer for 10 minutes. */
  shortGuessCheck(): Observable<ShortGuessCheck> {
    return this.http.get<ShortGuessCheck>('/api/format-predictor/short-guess-check');
  }
}
