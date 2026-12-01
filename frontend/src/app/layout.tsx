import type { Metadata } from "next";
import "../index.css";
import "./globals.css";
import "../App.css";

export const metadata: Metadata = {
  title: "Building Operations",
  description: "Manage buildings, repairs, residents, and statements.",
};

export default function RootLayout({
  children,
}: Readonly<{ children: React.ReactNode }>) {
  return (
    <html lang="en">
      <body>{children}</body>
    </html>
  );
}
