import { useState } from "react";
import { useNavigate } from "react-router-dom";
import { ArrowLeft } from "lucide-react";
import { Button } from "@/shared/components/ui/button";
import { CreateClientForm } from "./CreateClientForm";

export function CreateClientPage() {
  const navigate = useNavigate();
  const [saving, setSaving] = useState(false);

  return (
    <div className="min-h-page bg-background">
      <header className="flex items-center px-6 py-3 border-b bg-background sticky short-viewport:relative top-[var(--shell-top,0px)] z-10">
        <Button
          variant="ghost"
          size="sm"
          onClick={() => navigate("/clients")}
          className="gap-1.5"
          disabled={saving}
        >
          <ArrowLeft className="h-4 w-4" />
          Clients
        </Button>
      </header>

      <main className="max-w-lg mx-auto px-4 py-8 space-y-5">
        <h2 className="text-base font-semibold">New Client</h2>
        <CreateClientForm
          onSavingChange={setSaving}
          onCreated={(client) => navigate(`/clients/${client.id}`)}
        />
      </main>
    </div>
  );
}
