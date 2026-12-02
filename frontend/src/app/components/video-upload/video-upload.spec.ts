import { ComponentFixture, TestBed } from '@angular/core/testing';
import { HttpErrorResponse, HttpEvent, HttpEventType, HttpResponse } from '@angular/common/http';
import { provideRouter, Router } from '@angular/router';
import { Subject } from 'rxjs';
import { VideoUpload } from './video-upload';
import { VideoService } from '../../services/video.service';

describe('VideoUpload', () => {
  let fixture: ComponentFixture<VideoUpload>;
  let component: VideoUpload;
  let videoService: { uploadVideo: ReturnType<typeof vi.fn> };
  let upload: Subject<HttpEvent<unknown>>;
  let navigate: ReturnType<typeof vi.spyOn>;

  const el = () => fixture.nativeElement as HTMLElement;
  const file = new File(['video-bytes'], 'clip.mp4', { type: 'video/mp4' });

  beforeEach(async () => {
    upload = new Subject();
    videoService = { uploadVideo: vi.fn(() => upload) };

    await TestBed.configureTestingModule({
      imports: [VideoUpload],
      providers: [provideRouter([]), { provide: VideoService, useValue: videoService }],
    }).compileComponents();

    navigate = vi.spyOn(TestBed.inject(Router), 'navigate').mockResolvedValue(true);
    fixture = TestBed.createComponent(VideoUpload);
    component = fixture.componentInstance;
    await fixture.whenStable();
  });

  afterEach(() => {
    vi.useRealTimers();
    vi.restoreAllMocks();
  });

  it('stores the selected file', () => {
    component.onFileSelected({ target: { files: [file] } } as unknown as Event);
    expect(component.selectedFile).toBe(file);
  });

  it('keeps the previous file when the selection is empty', () => {
    component.selectedFile = file;
    component.onFileSelected({ target: { files: [] } } as unknown as Event);
    expect(component.selectedFile).toBe(file);
  });

  describe('validation', () => {
    it('requires a file', async () => {
      component.title = 'Title';

      el().querySelector('form')!.dispatchEvent(new Event('submit'));
      await fixture.whenStable();

      expect(videoService.uploadVideo).not.toHaveBeenCalled();
      expect(el().querySelector('.error')?.textContent).toContain(
        'Enter a title and select a video file',
      );
    });

    it('requires a non-blank title', () => {
      component.selectedFile = file;
      component.title = '   ';
      component.onSubmit();
      expect(videoService.uploadVideo).not.toHaveBeenCalled();
      expect(component.errorMessage).toBe('Enter a title and select a video file');
    });
  });

  describe('upload', () => {
    beforeEach(() => {
      component.selectedFile = file;
      component.title = 'My clip';
    });

    it('sends title, description and file as FormData', () => {
      component.description = 'About it';
      component.onSubmit();

      const formData = videoService.uploadVideo.mock.calls[0][0] as FormData;
      expect(formData.get('title')).toBe('My clip');
      expect(formData.get('description')).toBe('About it');
      expect((formData.get('file') as File).name).toBe('clip.mp4');
      expect(component.isUploading()).toBe(true);
      expect(component.uploadProgress()).toBe(0);
    });

    it('omits an empty description', () => {
      component.onSubmit();
      const formData = videoService.uploadVideo.mock.calls[0][0] as FormData;
      expect(formData.has('description')).toBe(false);
    });

    it('tracks upload progress and renders the progress bar', async () => {
      component.onSubmit();

      upload.next({ type: HttpEventType.UploadProgress, loaded: 25, total: 100 });
      expect(component.uploadProgress()).toBe(25);
      upload.next({ type: HttpEventType.UploadProgress, loaded: 2, total: 3 });
      expect(component.uploadProgress()).toBe(67);

      await fixture.whenStable();
      expect(el().querySelector('.progress-text')?.textContent).toContain('67%');
      expect((el().querySelector('button[type="submit"]') as HTMLButtonElement).disabled).toBe(
        true,
      );
    });

    it('ignores progress events without a total', () => {
      component.onSubmit();
      upload.next({ type: HttpEventType.UploadProgress, loaded: 25 });
      expect(component.uploadProgress()).toBe(0);
    });

    it('switches to processing on response and navigates to /videos after 3s', async () => {
      vi.useFakeTimers();
      component.onSubmit();

      upload.next(new HttpResponse({ status: 200, body: { id: 'v1' } }));

      expect(component.isUploading()).toBe(false);
      expect(component.isProcessing()).toBe(true);
      expect(navigate).not.toHaveBeenCalled();

      vi.advanceTimersByTime(3000);
      expect(navigate).toHaveBeenCalledWith(['/videos']);
    });

    it('shows the backend error and re-enables the form on failure', () => {
      vi.spyOn(console, 'error').mockImplementation(() => {});
      component.onSubmit();

      upload.error(
        new HttpErrorResponse({
          status: 400,
          error: { errors: { File: ['Unsupported format.'] } },
        }),
      );

      expect(component.errorMessage).toBe('Unsupported format.');
      expect(component.isUploading()).toBe(false);
      expect(component.isProcessing()).toBe(false);
    });

    it('falls back to a generic error message', () => {
      vi.spyOn(console, 'error').mockImplementation(() => {});
      component.onSubmit();
      upload.error(new HttpErrorResponse({ status: 0 }));
      expect(component.errorMessage).toBe('Failed to upload video');
    });
  });
});
