import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter, Router } from '@angular/router';
import { of, Subject, throwError } from 'rxjs';
import { PostCreate } from './post-create';
import { PostService } from '../../services/post.service';

describe('PostCreate', () => {
  let fixture: ComponentFixture<PostCreate>;
  let component: PostCreate;
  let postService: { uploadImage: ReturnType<typeof vi.fn>; createPost: ReturnType<typeof vi.fn> };
  let navigate: ReturnType<typeof vi.spyOn>;

  const el = () => fixture.nativeElement as HTMLElement;

  const fileEvent = (files: File[]) =>
    ({
      target: { files: Object.assign(files, { item: (i: number) => files[i] }) },
    }) as unknown as Event;

  beforeEach(async () => {
    postService = { uploadImage: vi.fn(), createPost: vi.fn() };

    await TestBed.configureTestingModule({
      imports: [PostCreate],
      providers: [provideRouter([]), { provide: PostService, useValue: postService }],
    }).compileComponents();

    navigate = vi.spyOn(TestBed.inject(Router), 'navigate').mockResolvedValue(true);
    fixture = TestBed.createComponent(PostCreate);
    component = fixture.componentInstance;
    await fixture.whenStable();
  });

  describe('cover image', () => {
    it('uploads the selected file and shows a preview', async () => {
      const upload = new Subject<{ url: string }>();
      postService.uploadImage.mockReturnValue(upload);
      const file = new File(['x'], 'cover.png', { type: 'image/png' });

      component.onFileSelected(fileEvent([file]));
      expect(postService.uploadImage).toHaveBeenCalledWith(file);
      expect(component.isUploading()).toBe(true);
      await fixture.whenStable();
      expect(el().querySelector('.loading')).not.toBeNull();
      expect((el().querySelector('button[type="submit"]') as HTMLButtonElement).disabled).toBe(
        true,
      );

      upload.next({ url: 'http://minio/cover.png' });
      await fixture.whenStable();

      expect(component.isUploading()).toBe(false);
      expect(component.coverImageUrl()).toBe('http://minio/cover.png');
      expect(el().querySelector('.preview img')?.getAttribute('src')).toBe(
        'http://minio/cover.png',
      );
    });

    it('shows an error when the upload fails', () => {
      postService.uploadImage.mockReturnValue(throwError(() => new Error('500')));

      component.onFileSelected(fileEvent([new File(['x'], 'cover.png')]));

      expect(component.errorMessage).toBe('Failed to upload cover image');
      expect(component.isUploading()).toBe(false);
      expect(component.coverImageUrl()).toBeNull();
    });

    it('ignores an empty selection', () => {
      component.onFileSelected(fileEvent([]));
      component.onFileSelected({ target: { files: null } } as unknown as Event);
      expect(postService.uploadImage).not.toHaveBeenCalled();
    });
  });

  describe('submit', () => {
    it('requires title and content', async () => {
      component.title = '  ';
      component.content = 'Body';

      el().querySelector('form')!.dispatchEvent(new Event('submit'));
      await fixture.whenStable();

      expect(postService.createPost).not.toHaveBeenCalled();
      expect(el().querySelector('.error')?.textContent).toContain('Title and content are required');
    });

    it('creates the post with the uploaded cover and navigates to it', () => {
      postService.createPost.mockReturnValue(of({ id: 'new-post' }));
      component.title = 'Title';
      component.content = 'Body';
      component.coverImageUrl.set('http://minio/cover.png');

      component.onSubmit();

      expect(postService.createPost).toHaveBeenCalledWith({
        title: 'Title',
        content: 'Body',
        coverImageUrl: 'http://minio/cover.png',
      });
      expect(component.isSubmitting()).toBe(true);
      expect(navigate).toHaveBeenCalledWith(['/posts', 'new-post']);
    });

    it('omits coverImageUrl when no cover was uploaded', () => {
      postService.createPost.mockReturnValue(of({ id: 'new-post' }));
      component.title = 'Title';
      component.content = 'Body';

      component.onSubmit();

      expect(postService.createPost).toHaveBeenCalledWith({
        title: 'Title',
        content: 'Body',
        coverImageUrl: undefined,
      });
    });

    it('shows an error and re-enables the form when creation fails', () => {
      postService.createPost.mockReturnValue(throwError(() => new Error('500')));
      component.title = 'Title';
      component.content = 'Body';

      component.onSubmit();

      expect(component.errorMessage).toBe('Failed to create post');
      expect(component.isSubmitting()).toBe(false);
      expect(navigate).not.toHaveBeenCalled();
    });
  });
});
