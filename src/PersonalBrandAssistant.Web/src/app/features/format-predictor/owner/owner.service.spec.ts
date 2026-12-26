import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { OwnerChannelsService } from './owner.service';
import { channel, owner, shortGuess } from './owner.testing';

describe('OwnerChannelsService', () => {
  let service: OwnerChannelsService;
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting()] });
    service = TestBed.inject(OwnerChannelsService);
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => http.verify());

  it('should read the owner channels', () => {
    service.get().subscribe();
    http.expectOne({ method: 'GET', url: '/api/format-predictor/owner-channels' }).flush(owner());
  });

  it('should register with the ID, format and planned length as the body', () => {
    service.register({ channelId: 'FIXTURE_UCa', formatId: 'f1', plannedLength: 'Shorts' }).subscribe();
    const req = http.expectOne({ method: 'POST', url: '/api/format-predictor/owner-channels' });
    expect(req.request.body).toEqual({ channelId: 'FIXTURE_UCa', formatId: 'f1', plannedLength: 'Shorts' });
    req.flush(channel());
  });

  it('should add a note to the channel\'s row', () => {
    service.addNote('row-1', 'New narrator.').subscribe();
    const req = http.expectOne({ method: 'POST', url: '/api/format-predictor/owner-channels/row-1/notes' });
    expect(req.request.body).toEqual({ text: 'New narrator.' });
    req.flush({ id: 'n1', writtenAt: '2027-03-26T10:00:00Z', text: 'New narrator.' });
  });

  it('should run the Short-guess check', () => {
    service.shortGuessCheck().subscribe();
    http.expectOne({ method: 'GET', url: '/api/format-predictor/short-guess-check' }).flush(shortGuess());
  });
});
