// src/app/components/navbar/navbar.component.ts
import { Component, inject } from '@angular/core';
import { Router, RouterLink } from '@angular/router';
import { AuthService } from '../../services/auth.service';
import { SearchBox } from '../search-box/search-box';

@Component({
  selector: 'app-navbar',
  standalone: true,
  imports: [RouterLink, SearchBox],
  templateUrl: './navbar.html',
  styleUrl: './navbar.scss'
})
export class Navbar {
  authService = inject(AuthService);
  private router = inject(Router);

  onLogout() {
    this.authService.logout().subscribe(() => this.router.navigate(['/login']));
  }
}