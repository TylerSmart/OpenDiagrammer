import { ComponentFixture, TestBed } from '@angular/core/testing';
import { CanvasFindBarComponent } from './canvas-find-bar.component';

describe('CanvasFindBarComponent', () => {
  let fixture: ComponentFixture<CanvasFindBarComponent>;
  let component: CanvasFindBarComponent;

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [CanvasFindBarComponent],
    }).compileComponents();

    fixture = TestBed.createComponent(CanvasFindBarComponent);
    component = fixture.componentInstance;
    fixture.detectChanges();
  });

  it('formats match counter label accurately', () => {
    expect(component.matchLabel()).toBe('');

    fixture.componentRef.setInput('query', 'missing');
    fixture.componentRef.setInput('matchCount', 0);
    fixture.detectChanges();
    expect(component.matchLabel()).toBe('0 / 0');

    fixture.componentRef.setInput('query', 'api');
    fixture.componentRef.setInput('matchCount', 4);
    fixture.componentRef.setInput('activeMatchIndex', 1);
    fixture.detectChanges();
    expect(component.matchLabel()).toBe('2 / 4');
  });

  it('emits queryChange, next, prev, and closeFind on keyboard actions', () => {
    const querySpy = vi.fn();
    const nextSpy = vi.fn();
    const prevSpy = vi.fn();
    const closeSpy = vi.fn();

    component.queryChange.subscribe(querySpy);
    component.navigateNext.subscribe(nextSpy);
    component.navigatePrev.subscribe(prevSpy);
    component.closeFind.subscribe(closeSpy);

    const inputEl = fixture.nativeElement.querySelector('input.find-input') as HTMLInputElement;
    inputEl.value = 'Service';
    inputEl.dispatchEvent(new Event('input'));
    expect(querySpy).toHaveBeenCalledWith('Service');

    inputEl.dispatchEvent(new KeyboardEvent('keydown', { key: 'Enter' }));
    expect(nextSpy).toHaveBeenCalledTimes(1);

    inputEl.dispatchEvent(new KeyboardEvent('keydown', { key: 'Enter', shiftKey: true }));
    expect(prevSpy).toHaveBeenCalledTimes(1);

    inputEl.dispatchEvent(new KeyboardEvent('keydown', { key: 'Escape' }));
    expect(closeSpy).toHaveBeenCalledTimes(1);
  });
});
