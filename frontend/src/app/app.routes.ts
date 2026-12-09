import { Routes } from '@angular/router';
import {
  adminGuard,
  authGuard,
  guestGuard,
  managerGuard,
  resourceEditorGuard,
  sessionGuard,
  visitorGuard,
} from './core/guards/auth.guard';
import { Shell } from './layout/shell/shell';

export const routes: Routes = [
  {
    // The public front page. Signed-in users go straight to their dashboard instead.
    path: '',
    pathMatch: 'full',
    canActivate: [guestGuard],
    title: $localize`:@@title.home:SmartDesk · Office resources and reservations`,
    loadComponent: () => import('./features/home/home').then((m) => m.Home),
  },
  {
    path: 'login',
    canActivate: [guestGuard],
    title: $localize`:@@title.login:Sign in · SmartDesk`,
    loadComponent: () => import('./features/login/login').then((m) => m.Login),
  },
  {
    path: 'register',
    canActivate: [guestGuard],
    title: $localize`:@@title.register:Create an account · SmartDesk`,
    loadComponent: () => import('./features/register/register').then((m) => m.Register),
  },
  {
    // Both open to anyone: the reset link may be opened on a device that's still signed in.
    path: 'forgot-password',
    title: $localize`:@@title.forgotPassword:Forgot password · SmartDesk`,
    loadComponent: () =>
      import('./features/password/forgot-password').then((m) => m.ForgotPassword),
  },
  {
    path: 'reset-password',
    title: $localize`:@@title.resetPassword:Choose a new password · SmartDesk`,
    loadComponent: () => import('./features/password/reset-password').then((m) => m.ResetPassword),
  },
  {
    // Outside the shell: while a temporary password must be replaced, nothing else is reachable.
    path: 'change-password',
    canActivate: [sessionGuard],
    title: $localize`:@@title.changePassword:Change your password · SmartDesk`,
    loadComponent: () =>
      import('./features/password/change-password').then((m) => m.ChangePassword),
  },
  {
    // Outside the shell, so only the sheet with the QR code prints (ADR-0030).
    path: 'resources/:id/check-in-poster',
    canActivate: [authGuard, resourceEditorGuard],
    title: $localize`:@@title.checkInPoster:QR code for checking in · SmartDesk`,
    loadComponent: () =>
      import('./features/check-in-poster/check-in-poster').then((m) => m.CheckInPoster),
  },
  {
    // Many resources' QR codes as labels, eight to an A4 sheet (ADR-0037). Outside the shell,
    // so only the labels print.
    path: 'resources/qr-labels',
    canActivate: [authGuard, resourceEditorGuard],
    title: $localize`:@@title.qrLabels:QR labels · SmartDesk`,
    loadComponent: () => import('./features/qr-labels/qr-labels').then((m) => m.QrLabels),
  },
  {
    // A screen in the office's lobby (ADR-0064): no user and no shell, just the rooms, the free
    // desks and who's in, as numbers. The link it's opened with carries the screen's own token.
    path: 'lobby',
    title: $localize`:@@title.lobby:Lobby screen · SmartDesk`,
    loadComponent: () => import('./features/lobby/lobby').then((m) => m.Lobby),
  },
  {
    // The screen at a resource's door (ADR-0034): no user and no shell, just the room and its
    // changing QR code. The link it's opened with carries the screen's own token.
    path: 'door/:resourceId',
    title: $localize`:@@title.door:Door screen · SmartDesk`,
    loadComponent: () => import('./features/door-screen/door-screen').then((m) => m.DoorScreen),
  },
  {
    // The page a QR code opens, for someone without an account (ADR-0050): no shell, just the
    // room, a check-in for whoever's booking is waiting, and a way to report a problem. The
    // printed codes keep their address: signed in, the same one is the resource's page in the
    // shell, below.
    path: 'check-in/:resourceId',
    canMatch: [visitorGuard],
    title: $localize`:@@title.checkIn:Check in · SmartDesk`,
    loadComponent: () => import('./features/door-visit/door-visit').then((m) => m.DoorVisit),
  },
  {
    // A visitor's invitation (ADR-0069), opened on their own phone: no account and no shell. The
    // link it's opened with carries the visit's own token.
    path: 'visit/:visitId',
    title: $localize`:@@title.visit:Your visit · SmartDesk`,
    loadComponent: () =>
      import('./features/visit-invitation/visit-invitation').then((m) => m.VisitInvitation),
  },
  {
    // Every signed-in screen renders inside the shell. canActivateChild re-checks the
    // session on each navigation, so an expired token is caught before the screen loads.
    path: '',
    component: Shell,
    canActivate: [authGuard],
    canActivateChild: [authGuard],
    children: [
      {
        path: 'dashboard',
        title: $localize`:@@title.dashboard:Dashboard · SmartDesk`,
        loadComponent: () => import('./features/dashboard/dashboard').then((m) => m.Dashboard),
      },
      {
        path: 'resources',
        title: $localize`:@@title.resources:Resources · SmartDesk`,
        loadComponent: () => import('./features/resources/resources').then((m) => m.Resources),
      },
      {
        path: 'resources/new',
        title: $localize`:@@title.newResource:New resource · SmartDesk`,
        canActivate: [resourceEditorGuard],
        loadComponent: () =>
          import('./features/resources/resource-form/resource-form').then((m) => m.ResourceForm),
      },
      {
        path: 'resources/:id/edit',
        title: $localize`:@@title.editResource:Edit resource · SmartDesk`,
        canActivate: [resourceEditorGuard],
        loadComponent: () =>
          import('./features/resources/resource-form/resource-form').then((m) => m.ResourceForm),
      },
      {
        path: 'availability',
        title: $localize`:@@title.availability:Availability · SmartDesk`,
        loadComponent: () =>
          import('./features/availability/availability').then((m) => m.Availability),
      },
      {
        path: 'calendar',
        title: $localize`:@@title.calendar:Calendar · SmartDesk`,
        loadComponent: () => import('./features/calendar/calendar').then((m) => m.Calendar),
      },
      {
        path: 'floor-plan',
        title: $localize`:@@title.floorPlan:Floor plan · SmartDesk`,
        loadComponent: () => import('./features/floor-plan/floor-plan').then((m) => m.FloorPlan),
      },
      {
        // Who's in the office on a day (ADR-0063).
        path: 'whos-in',
        title: $localize`:@@title.whosIn:Who's in · SmartDesk`,
        loadComponent: () => import('./features/whos-in/whos-in').then((m) => m.WhosIn),
      },
      {
        // Everyone's own visitors, and reception's day for Admins (ADR-0069).
        path: 'visitors',
        title: $localize`:@@title.visitors:Visitors · SmartDesk`,
        loadComponent: () => import('./features/visitors/visitors').then((m) => m.Visitors),
      },
      {
        path: 'reservations/new',
        title: $localize`:@@title.newReservation:Book a resource · SmartDesk`,
        loadComponent: () =>
          import('./features/reservation/reservation-form').then((m) => m.ReservationForm),
      },
      {
        // Owner or Admin; the form turns read-only for anyone else, and the API decides.
        path: 'reservations/:id/edit',
        title: $localize`:@@title.editReservation:Change reservation · SmartDesk`,
        loadComponent: () =>
          import('./features/reservation/reservation-form').then((m) => m.ReservationForm),
      },
      {
        // Where a resource's QR code leads (ADR-0030). Signed out, the guard sends the phone
        // to sign in first and back here afterwards, code and all.
        path: 'check-in/:resourceId',
        title: $localize`:@@title.checkIn:Check in · SmartDesk`,
        loadComponent: () => import('./features/check-in/check-in').then((m) => m.CheckIn),
      },
      {
        path: 'reservations/mine',
        title: $localize`:@@title.myReservations:My reservations · SmartDesk`,
        loadComponent: () =>
          import('./features/my-reservations/my-reservations').then((m) => m.MyReservations),
      },
      {
        path: 'inbox',
        title: $localize`:@@title.inbox:Inbox · SmartDesk`,
        loadComponent: () => import('./features/inbox/inbox').then((m) => m.Inbox),
      },
      {
        path: 'profile',
        title: $localize`:@@title.profile:My profile · SmartDesk`,
        loadComponent: () => import('./features/profile/profile').then((m) => m.Profile),
      },
      {
        path: 'guide',
        title: $localize`:@@title.guide:How SmartDesk works · SmartDesk`,
        loadComponent: () => import('./features/guide/guide').then((m) => m.Guide),
      },
      {
        path: 'admin',
        title: $localize`:@@title.admin:Admin · SmartDesk`,
        canActivate: [adminGuard],
        loadComponent: () => import('./features/admin/admin').then((m) => m.Admin),
      },
      {
        path: 'admin/users',
        title: $localize`:@@title.users:Users · SmartDesk`,
        canActivate: [adminGuard],
        loadComponent: () => import('./features/users/users').then((m) => m.Users),
      },
      {
        path: 'team',
        title: $localize`:@@title.team:My team · SmartDesk`,
        canActivate: [managerGuard],
        loadComponent: () => import('./features/team/team').then((m) => m.Team),
      },
      {
        path: 'admin/reports',
        title: $localize`:@@title.report:Usage report · SmartDesk`,
        canActivate: [adminGuard],
        loadComponent: () => import('./features/reports/usage-report').then((m) => m.UsageReport),
      },
      {
        // Reported problems (ADR-0037): an admin's every one, a manager's on their team's own.
        path: 'issues',
        title: $localize`:@@title.issues:Reported problems · SmartDesk`,
        canActivate: [resourceEditorGuard],
        loadComponent: () => import('./features/issues/issues').then((m) => m.Issues),
      },
      {
        // What waits for an Admin's approval (ADR-0049).
        path: 'admin/approvals',
        title: $localize`:@@title.approvals:Approvals · SmartDesk`,
        canActivate: [adminGuard],
        loadComponent: () => import('./features/approvals/approvals').then((m) => m.Approvals),
      },
      {
        // Announcements on everyone's dashboard and the lobby screens (ADR-0065).
        path: 'admin/announcements',
        title: $localize`:@@title.announcements:Announcements · SmartDesk`,
        canActivate: [adminGuard],
        loadComponent: () =>
          import('./features/announcements/announcements').then((m) => m.AnnouncementsAdmin),
      },
      {
        // The office's lobby screens, set up and taken down (ADR-0064).
        path: 'admin/lobby-screens',
        title: $localize`:@@title.lobbyScreens:Lobby screens · SmartDesk`,
        canActivate: [adminGuard],
        loadComponent: () =>
          import('./features/lobby-screens/lobby-screens').then((m) => m.LobbyScreens),
      },
      {
        // Who changed what, and when (ADR-0052); ?resourceId= for one resource's.
        path: 'admin/history',
        title: $localize`:@@title.history:History · SmartDesk`,
        canActivate: [adminGuard],
        loadComponent: () => import('./features/history/history').then((m) => m.AuditHistory),
      },
      {
        // The rules bookings keep to (ADR-0046).
        path: 'admin/rules',
        title: $localize`:@@title.rules:Booking rules · SmartDesk`,
        canActivate: [adminGuard],
        loadComponent: () =>
          import('./features/booking-rules/booking-rules').then((m) => m.BookingRulesAdmin),
      },
      {
        path: 'admin/blocks',
        title: $localize`:@@title.blocks:Blocked windows · SmartDesk`,
        canActivate: [adminGuard],
        loadComponent: () =>
          import('./features/resource-blocks/resource-blocks').then((m) => m.ResourceBlocks),
      },
    ],
  },
  // Unknown address: the front page, which forwards signed-in users to their dashboard.
  { path: '**', redirectTo: '' },
];
