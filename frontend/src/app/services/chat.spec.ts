import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ChatService } from './chat.service';
import { ChatMessage } from '../models/chat.models';

// A fake hub connection + builder so no real SignalR connection is ever opened.
const hub = vi.hoisted(() => {
  const connection = {
    state: 'Disconnected',
    handlers: {} as Record<string, (...args: unknown[]) => void>,
    start: vi.fn(),
    stop: vi.fn(),
    invoke: vi.fn(),
    on: vi.fn(),
  };
  const builder = {
    withUrl: vi.fn(),
    withAutomaticReconnect: vi.fn(),
    build: vi.fn(),
  };
  return { connection, builder };
});

vi.mock('@microsoft/signalr', () => ({
  HubConnectionState: {
    Disconnected: 'Disconnected',
    Connecting: 'Connecting',
    Connected: 'Connected',
    Disconnecting: 'Disconnecting',
    Reconnecting: 'Reconnecting',
  },
  HubConnectionBuilder: vi.fn(function () {
    return hub.builder;
  }),
}));

const GATEWAY = 'http://localhost:5000';

const message = (overrides: Partial<ChatMessage> = {}): ChatMessage => ({
  id: 'm1',
  senderId: 'bob',
  senderName: 'Bob',
  receiverId: 'me',
  content: 'hi',
  sentAt: '2026-01-01T10:00:00Z',
  ...overrides,
});

describe('ChatService', () => {
  let service: ChatService;
  let http: HttpTestingController;
  const { connection, builder } = hub;

  beforeEach(() => {
    vi.clearAllMocks();
    connection.state = 'Disconnected';
    connection.handlers = {};
    connection.start.mockResolvedValue(undefined);
    connection.stop.mockResolvedValue(undefined);
    connection.invoke.mockResolvedValue(undefined);
    connection.on.mockImplementation((name: string, fn: (...args: unknown[]) => void) => {
      connection.handlers[name] = fn;
    });
    builder.withUrl.mockReturnValue(builder);
    builder.withAutomaticReconnect.mockReturnValue(builder);
    builder.build.mockReturnValue(connection);
    vi.spyOn(console, 'log').mockImplementation(() => {});
    vi.spyOn(console, 'error').mockImplementation(() => {});

    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting()],
    });
    service = TestBed.inject(ChatService);
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => {
    http.verify();
    vi.restoreAllMocks();
  });

  describe('startConnection()', () => {
    it('builds the hub through the gateway with credentials and auto-reconnect, then starts it', () => {
      service.startConnection();

      expect(builder.withUrl).toHaveBeenCalledWith(`${GATEWAY}/hubs/chat`, {
        withCredentials: true,
      });
      expect(builder.withAutomaticReconnect).toHaveBeenCalled();
      expect(builder.build).toHaveBeenCalledTimes(1);
      expect(connection.start).toHaveBeenCalledTimes(1);
      expect(connection.on).toHaveBeenCalledWith('ReceiveMessage', expect.any(Function));
      expect(connection.on).toHaveBeenCalledWith('MessageSent', expect.any(Function));
    });

    it('does not rebuild an already connected hub', () => {
      service.startConnection();
      connection.state = 'Connected';

      service.startConnection();

      expect(builder.build).toHaveBeenCalledTimes(1);
      expect(connection.start).toHaveBeenCalledTimes(1);
    });

    it.each(['Connecting', 'Reconnecting'])('does not open a second hub while %s', (state) => {
      service.startConnection();
      connection.state = state;

      service.startConnection();

      expect(builder.build).toHaveBeenCalledTimes(1);
      expect(connection.start).toHaveBeenCalledTimes(1);
    });

    it('replaces a hub that ended up Disconnected (e.g. a failed start)', () => {
      service.startConnection();
      connection.state = 'Disconnected';

      service.startConnection();

      expect(builder.build).toHaveBeenCalledTimes(2);
      expect(connection.start).toHaveBeenCalledTimes(2);
    });

    it('logs (and swallows) start errors', async () => {
      connection.start.mockRejectedValue(new Error('401'));
      service.startConnection();
      await Promise.resolve();
      await Promise.resolve();
      expect(console.error).toHaveBeenCalledWith('SignalR connection error:', expect.any(Error));
    });
  });

  describe('hub events', () => {
    beforeEach(() => service.startConnection());

    it('ReceiveMessage appends messages from the active conversation partner', () => {
      service.activeUser.set({ id: 'bob', userName: 'bob', displayName: 'Bob' });
      const incoming = message();

      connection.handlers['ReceiveMessage'](incoming);

      expect(service.messages()).toEqual([incoming]);
    });

    it('ReceiveMessage ignores messages from other users', () => {
      service.activeUser.set({ id: 'carol', userName: 'carol', displayName: 'Carol' });

      connection.handlers['ReceiveMessage'](message({ senderId: 'bob' }));

      expect(service.messages()).toEqual([]);
    });

    it('ReceiveMessage ignores messages when no conversation is open', () => {
      connection.handlers['ReceiveMessage'](message());
      expect(service.messages()).toEqual([]);
    });

    it('MessageSent always appends the echoed message', () => {
      const existing = message({ id: 'm0' });
      service.messages.set([existing]);
      const sent = message({ id: 'm2', senderId: 'me', receiverId: 'bob' });

      connection.handlers['MessageSent'](sent);

      expect(service.messages()).toEqual([existing, sent]);
    });
  });

  describe('sendMessage()', () => {
    it('invokes SendMessage on a connected hub', () => {
      service.startConnection();
      connection.state = 'Connected';

      service.sendMessage('bob', 'hello');

      expect(connection.invoke).toHaveBeenCalledWith('SendMessage', 'bob', 'hello');
    });

    it('does nothing when the hub was never started', () => {
      service.sendMessage('bob', 'hello');
      expect(connection.invoke).not.toHaveBeenCalled();
      expect(console.error).toHaveBeenCalledWith('Chat connection is not ready');
    });

    it('does nothing while the hub is not yet connected', () => {
      service.startConnection();
      connection.state = 'Connecting';

      service.sendMessage('bob', 'hello');

      expect(connection.invoke).not.toHaveBeenCalled();
    });
  });

  it('stopConnection() stops the hub and forgets it', () => {
    service.startConnection();
    connection.state = 'Connected';

    service.stopConnection();
    expect(connection.stop).toHaveBeenCalledTimes(1);

    // Forgotten: sending now fails fast instead of invoking the stopped hub.
    service.sendMessage('bob', 'hello');
    expect(connection.invoke).not.toHaveBeenCalled();
  });

  it('stopConnection() is safe without a connection', () => {
    expect(() => service.stopConnection()).not.toThrow();
  });

  it('getUsers() GETs the chat contacts', () => {
    const users = [{ id: 'bob', userName: 'bob', displayName: 'Bob' }];
    let result: unknown;
    service.getUsers().subscribe((r) => (result = r));

    const req = http.expectOne(`${GATEWAY}/api/chats/users`);
    expect(req.request.method).toBe('GET');
    req.flush(users);
    expect(result).toEqual(users);
  });

  it('loadHistory() replaces messages with the server history', () => {
    service.messages.set([message({ id: 'old' })]);
    const history = [message({ id: 'h1' }), message({ id: 'h2' })];

    service.loadHistory('bob');
    const req = http.expectOne(`${GATEWAY}/api/chats/bob/messages`);
    expect(req.request.method).toBe('GET');
    req.flush(history);

    expect(service.messages()).toEqual(history);
  });

  it('loadHistory() keeps the current messages on error', () => {
    const current = [message({ id: 'old' })];
    service.messages.set(current);

    service.loadHistory('bob');
    http
      .expectOne(`${GATEWAY}/api/chats/bob/messages`)
      .flush(null, { status: 500, statusText: 'Server Error' });

    expect(service.messages()).toEqual(current);
    expect(console.error).toHaveBeenCalled();
  });
});
