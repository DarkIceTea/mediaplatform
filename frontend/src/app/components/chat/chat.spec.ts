import { ComponentFixture, TestBed } from '@angular/core/testing';
import { signal } from '@angular/core';
import { of, throwError } from 'rxjs';
import { Chat } from './chat';
import { ChatService } from '../../services/chat.service';
import { AuthService } from '../../services/auth.service';
import { ChatMessage, ChatUser } from '../../models/chat.models';

const bob: ChatUser = { id: 'bob', userName: 'bob', displayName: 'Bob' };
const carol: ChatUser = { id: 'carol', userName: 'carol', displayName: 'Carol' };

describe('Chat', () => {
  let fixture: ComponentFixture<Chat>;
  let component: Chat;
  let chatService: {
    messages: ReturnType<typeof signal<ChatMessage[]>>;
    activeUser: ReturnType<typeof signal<ChatUser | null>>;
    startConnection: ReturnType<typeof vi.fn>;
    stopConnection: ReturnType<typeof vi.fn>;
    getUsers: ReturnType<typeof vi.fn>;
    loadHistory: ReturnType<typeof vi.fn>;
    sendMessage: ReturnType<typeof vi.fn>;
  };

  const el = () => fixture.nativeElement as HTMLElement;

  const setup = async () => {
    await TestBed.configureTestingModule({
      imports: [Chat],
      providers: [
        { provide: ChatService, useValue: chatService },
        {
          provide: AuthService,
          useValue: {
            currentUser: signal({ id: 'me', userName: 'me', displayName: 'Me' }),
            isAuthenticated: signal(true),
          },
        },
      ],
    }).compileComponents();

    fixture = TestBed.createComponent(Chat);
    component = fixture.componentInstance;
    await fixture.whenStable();
  };

  beforeEach(() => {
    chatService = {
      messages: signal<ChatMessage[]>([]),
      activeUser: signal<ChatUser | null>(null),
      startConnection: vi.fn(),
      stopConnection: vi.fn(),
      getUsers: vi.fn(() => of([bob, carol])),
      loadHistory: vi.fn(),
      sendMessage: vi.fn(),
    };
  });

  afterEach(() => vi.restoreAllMocks());

  it('starts the hub connection and loads contacts on init', async () => {
    await setup();

    expect(chatService.startConnection).toHaveBeenCalledTimes(1);
    expect(component.users()).toEqual([bob, carol]);
    const names = [...el().querySelectorAll('.user-item .name')].map((n) => n.textContent);
    expect(names).toEqual(['Bob', 'Carol']);
    expect(el().querySelector('.select-prompt')).not.toBeNull();
  });

  it('shows an empty state when contacts fail to load', async () => {
    vi.spyOn(console, 'error').mockImplementation(() => {});
    chatService.getUsers.mockReturnValue(throwError(() => new Error('500')));
    await setup();

    expect(component.users()).toEqual([]);
    expect(el().querySelector('.empty-users')).not.toBeNull();
  });

  it('stops the hub connection on destroy', async () => {
    await setup();
    fixture.destroy();
    expect(chatService.stopConnection).toHaveBeenCalledTimes(1);
  });

  it('selecting a contact sets the active user and loads the history', async () => {
    await setup();

    (el().querySelectorAll('.user-item')[1] as HTMLElement).click();
    await fixture.whenStable();

    expect(chatService.activeUser()).toEqual(carol);
    expect(chatService.loadHistory).toHaveBeenCalledWith('carol');
    expect(el().querySelector('.user-item.active .name')?.textContent).toBe('Carol');
    expect(el().querySelector('.dialog-header')?.textContent).toContain('Carol');
  });

  it('renders messages and marks my own', async () => {
    await setup();
    chatService.activeUser.set(bob);
    chatService.messages.set([
      {
        id: 'm1',
        senderId: 'bob',
        senderName: 'Bob',
        receiverId: 'me',
        content: 'Hi!',
        sentAt: '2026-01-01T10:00:00Z',
      },
      {
        id: 'm2',
        senderId: 'me',
        senderName: 'Me',
        receiverId: 'bob',
        content: 'Hello',
        sentAt: '2026-01-01T10:01:00Z',
      },
    ]);
    await fixture.whenStable();

    const bubbles = el().querySelectorAll('.message-bubble');
    expect(bubbles.length).toBe(2);
    expect(bubbles[0].classList).not.toContain('my-message');
    expect(bubbles[1].classList).toContain('my-message');
    expect(bubbles[1].querySelector('.text')?.textContent).toBe('Hello');
  });

  describe('onSend()', () => {
    beforeEach(setup);

    it('sends the message to the active user and clears the input', () => {
      chatService.activeUser.set(bob);
      component.messageText = 'Hey Bob';

      component.onSend();

      expect(chatService.sendMessage).toHaveBeenCalledWith('bob', 'Hey Bob');
      expect(component.messageText).toBe('');
    });

    it('does not send without an active user', () => {
      component.messageText = 'Hey';
      component.onSend();
      expect(chatService.sendMessage).not.toHaveBeenCalled();
    });

    it('does not send blank text', () => {
      chatService.activeUser.set(bob);
      component.messageText = '   ';
      component.onSend();
      expect(chatService.sendMessage).not.toHaveBeenCalled();
    });

    it('is triggered by submitting the form', async () => {
      chatService.activeUser.set(bob);
      await fixture.whenStable();
      component.messageText = 'From form';

      el().querySelector('form.input-form')!.dispatchEvent(new Event('submit'));

      expect(chatService.sendMessage).toHaveBeenCalledWith('bob', 'From form');
    });
  });
});
