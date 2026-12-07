import type { Metadata } from "next";
import { WorkspaceLayout } from "../workspace-layout";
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
      <body>
        <WorkspaceLayout>{children}</WorkspaceLayout>
      </body>
    </html>
  );
}
